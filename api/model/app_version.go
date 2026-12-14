package model

import "go.mongodb.org/mongo-driver/bson/primitive"

// AppVersion 移动端版本发布记录（集合：app_version）
type AppVersion struct {
	Id                      primitive.ObjectID `json:"_id" bson:"_id,omitempty"`
	AppId                   string             `json:"app_id" bson:"app_id"`
	Platform                string             `json:"platform" bson:"platform"`
	VersionName             string             `json:"version_name" bson:"version_name"`
	VersionCode             int64              `json:"version_code" bson:"version_code"`
	MinSupportedVersionCode int64              `json:"min_supported_version_code" bson:"min_supported_version_code"`
	ForceUpdate             bool               `json:"force_update" bson:"force_update"`
	Title                   string             `json:"title" bson:"title"`
	ReleaseNotes            string             `json:"release_notes" bson:"release_notes"`
	FileName                string             `json:"file_name" bson:"file_name"`
	OriginalFileName        string             `json:"original_file_name" bson:"original_file_name"`
	FileSize                int64              `json:"file_size" bson:"file_size"`
	Sha256                  string             `json:"sha256" bson:"sha256"`
	FilePruned              bool               `json:"file_pruned" bson:"file_pruned"`
	FilePrunedAt            int64              `json:"file_pruned_at" bson:"file_pruned_at"`
	DownloadCount           int64              `json:"download_count" bson:"download_count"`
	Status                  string             `json:"status" bson:"status"`
	PublishedAt             int64              `json:"published_at" bson:"published_at"`
	CreatorId               string             `json:"creator_id" bson:"creator_id"`
	CreatorName             string             `json:"creator_name" bson:"creator_name"`
	UpdaterId               string             `json:"updater_id" bson:"updater_id"`
	UpdaterName             string             `json:"updater_name" bson:"updater_name"`
	CreatedAt               int64              `json:"created_at" bson:"created_at"`
	UpdatedAt               int64              `json:"updated_at" bson:"updated_at"`
	DeletedAt               int64              `json:"deleted_at" bson:"deleted_at"`
}
