package code

const (
	DefaultAppID              = "__UNI__F188260"
	DefaultAndroidPackageName = "uni.app.UNIF188260"
	DefaultWindowsAppID       = "zhengshi-wms-windows"

	AppPlatformAndroid = "android"
	AppPlatformWindows = "windows"

	AppVersionStatusDraft     = "draft"
	AppVersionStatusPublished = "published"
	AppVersionStatusDisabled  = "disabled"

	AppUpdateModeNone     = "none"
	AppUpdateModeOptional = "optional"
	AppUpdateModeForce    = "force"
)

func IsValidAppPlatform(platform string) bool {
	return platform == AppPlatformAndroid || platform == AppPlatformWindows
}

func DefaultAppIDForPlatform(platform string) string {
	if platform == AppPlatformWindows {
		return DefaultWindowsAppID
	}
	return DefaultAppID
}

func IsValidAppVersionStatus(status string) bool {
	switch status {
	case AppVersionStatusDraft, AppVersionStatusPublished, AppVersionStatusDisabled:
		return true
	default:
		return false
	}
}

func AppVersionStatusLabel(status string) string {
	switch status {
	case AppVersionStatusDraft:
		return "草稿"
	case AppVersionStatusPublished:
		return "已发布"
	case AppVersionStatusDisabled:
		return "已下架"
	default:
		return status
	}
}
