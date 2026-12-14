package app_version

import (
	"api/internal/types"
	"api/model"
	"api/pkg/code"
	"fmt"
	"path/filepath"
	"regexp"
	"sort"
	"strings"

	"go.mongodb.org/mongo-driver/bson/primitive"
)

var (
	versionNamePattern  = regexp.MustCompile(`^\d+\.\d+\.\d+(?:[-.][0-9A-Za-z.]+)?$`)
	downloadNameSanitze = regexp.MustCompile(`[^a-zA-Z0-9._-]+`)
)

func ValidateVersionName(versionName string) bool {
	return versionNamePattern.MatchString(strings.TrimSpace(versionName))
}

func NormalizeAppID(appID string) string {
	return NormalizeAppIDForPlatform(appID, code.AppPlatformAndroid)
}

func NormalizeAppIDForPlatform(appID, platform string) string {
	trimmed := strings.TrimSpace(appID)
	if trimmed == "" {
		return code.DefaultAppIDForPlatform(strings.ToLower(strings.TrimSpace(platform)))
	}
	return trimmed
}

func BuildDownloadURL(publicBaseURL, idHex string, versionCode int64) string {
	if strings.TrimSpace(idHex) == "" {
		return ""
	}
	rel := fmt.Sprintf("/app/version/download?id=%s&v=%d", idHex, versionCode)
	base := strings.TrimRight(strings.TrimSpace(publicBaseURL), "/")
	if base == "" {
		return rel
	}
	return base + rel
}

func FormatDownloadFileName(versionName string, versionCode int64) string {
	return FormatDownloadFileNameForPlatform(code.AppPlatformAndroid, versionName, versionCode, ".apk")
}

func FormatDownloadFileNameForPlatform(platform, versionName string, versionCode int64, storedFileName string) string {
	ext := strings.ToLower(filepath.Ext(strings.TrimSpace(storedFileName)))
	if ext == "" {
		if platform == code.AppPlatformWindows {
			ext = ".exe"
		} else {
			ext = ".apk"
		}
	}
	prefix := "ShuangxiWMS-Android"
	if platform == code.AppPlatformWindows {
		prefix = "ShuangxiWMS-Windows"
	}
	cleanVersion := downloadNameSanitze.ReplaceAllString(strings.TrimSpace(versionName), "-")
	cleanVersion = strings.Trim(cleanVersion, "-.")
	if cleanVersion == "" {
		return fmt.Sprintf("%s-%d%s", prefix, versionCode, ext)
	}
	return fmt.Sprintf("%s-v%s-%d%s", prefix, cleanVersion, versionCode, ext)
}

// EvaluateUpdate determines target latest published version and whether an update is optional or forced.
// To prevent skipping intermediate mandatory updates, effectiveMinCode considers both latest.MinSupportedVersionCode
// and the highest version_code among all currently published records marked force_update=true.
func EvaluateUpdate(clientVersionCode int64, published []model.AppVersion) (latest *model.AppVersion, updateMode string, effectiveMinCode int64) {
	var highestForceCode int64
	var latestDoc *model.AppVersion

	for i := range published {
		item := published[i]
		if item.DeletedAt != 0 || item.Status != code.AppVersionStatusPublished {
			continue
		}
		if item.ForceUpdate && item.VersionCode > highestForceCode {
			highestForceCode = item.VersionCode
		}
		if item.FilePruned || strings.TrimSpace(item.FileName) == "" {
			continue
		}
		if latestDoc == nil || item.VersionCode > latestDoc.VersionCode ||
			(item.VersionCode == latestDoc.VersionCode && item.UpdatedAt > latestDoc.UpdatedAt) {
			cp := item
			latestDoc = &cp
		}
	}

	if latestDoc == nil {
		return nil, code.AppUpdateModeNone, highestForceCode
	}

	effectiveMinCode = latestDoc.MinSupportedVersionCode
	if highestForceCode > effectiveMinCode {
		effectiveMinCode = highestForceCode
	}

	if clientVersionCode >= latestDoc.VersionCode {
		return latestDoc, code.AppUpdateModeNone, effectiveMinCode
	}
	if latestDoc.ForceUpdate || (effectiveMinCode > 0 && clientVersionCode < effectiveMinCode) {
		return latestDoc, code.AppUpdateModeForce, effectiveMinCode
	}
	return latestDoc, code.AppUpdateModeOptional, effectiveMinCode
}

// SelectProtectedVersionIDs selects at most `keep` version IDs per (platform, app_id) group
// whose package files must remain on disk.
// The currently active highest published version in each group is always protected first.
func SelectProtectedVersionIDs(versions []model.AppVersion, keep int) map[primitive.ObjectID]bool {
	if keep <= 0 {
		keep = defaultKeepLatestFiles
	}

	type groupKey struct {
		platform string
		appID    string
	}
	groups := make(map[groupKey][]model.AppVersion)
	for _, v := range versions {
		if v.DeletedAt != 0 || v.FilePruned || strings.TrimSpace(v.FileName) == "" {
			continue
		}
		key := groupKey{
			platform: strings.ToLower(strings.TrimSpace(v.Platform)),
			appID:    strings.TrimSpace(v.AppId),
		}
		groups[key] = append(groups[key], v)
	}

	protected := make(map[primitive.ObjectID]bool)
	for _, candidates := range groups {
		var latestPublished *model.AppVersion
		for i := range candidates {
			v := candidates[i]
			if v.Status == code.AppVersionStatusPublished {
				if latestPublished == nil || v.VersionCode > latestPublished.VersionCode ||
					(v.VersionCode == latestPublished.VersionCode && v.UpdatedAt > latestPublished.UpdatedAt) {
					cp := v
					latestPublished = &cp
				}
			}
		}

		sort.Slice(candidates, func(i, j int) bool {
			if candidates[i].VersionCode != candidates[j].VersionCode {
				return candidates[i].VersionCode > candidates[j].VersionCode
			}
			if candidates[i].UpdatedAt != candidates[j].UpdatedAt {
				return candidates[i].UpdatedAt > candidates[j].UpdatedAt
			}
			return candidates[i].CreatedAt > candidates[j].CreatedAt
		})

		groupProtected := 0
		if latestPublished != nil {
			protected[latestPublished.Id] = true
			groupProtected++
		}
		for _, item := range candidates {
			if groupProtected >= keep {
				break
			}
			if !protected[item.Id] {
				protected[item.Id] = true
				groupProtected++
			}
		}
	}
	return protected
}

func ToAppVersionItem(doc model.AppVersion, publicBaseURL string) types.AppVersionItem {
	downloadURL := ""
	if !doc.FilePruned && strings.TrimSpace(doc.FileName) != "" {
		downloadURL = BuildDownloadURL(publicBaseURL, doc.Id.Hex(), doc.VersionCode)
	}
	return types.AppVersionItem{
		Id:                      doc.Id.Hex(),
		AppId:                   doc.AppId,
		Platform:                doc.Platform,
		VersionName:             doc.VersionName,
		VersionCode:             doc.VersionCode,
		MinSupportedVersionCode: doc.MinSupportedVersionCode,
		ForceUpdate:             doc.ForceUpdate,
		Title:                   doc.Title,
		ReleaseNotes:            doc.ReleaseNotes,
		FileName:                doc.FileName,
		OriginalFileName:        doc.OriginalFileName,
		DownloadUrl:             downloadURL,
		FileSize:                doc.FileSize,
		Sha256:                  doc.Sha256,
		FilePruned:              doc.FilePruned,
		FilePrunedAt:            doc.FilePrunedAt,
		DownloadCount:           doc.DownloadCount,
		Status:                  doc.Status,
		StatusLabel:             code.AppVersionStatusLabel(doc.Status),
		PublishedAt:             doc.PublishedAt,
		CreatorName:             doc.CreatorName,
		UpdaterName:             doc.UpdaterName,
		CreatedAt:               doc.CreatedAt,
		UpdatedAt:               doc.UpdatedAt,
	}
}
