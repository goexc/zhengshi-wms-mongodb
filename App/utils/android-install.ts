// #ifdef APP-ANDROID
import Build from "android.os.Build";
import Intent from "android.content.Intent";
import Uri from "android.net.Uri";
import Settings from "android.provider.Settings";
// #endif

export function canRequestPackageInstalls(): boolean {
	// #ifdef APP-ANDROID
	try {
		if (Build.VERSION.SDK_INT < 26) return true;
		const activity = UTSAndroid.getUniActivity();
		if (activity == null) return true;
		return activity.getPackageManager().canRequestPackageInstalls();
	} catch (_) {
		return true;
	}
	// #endif
	// #ifndef APP-ANDROID
	return true;
	// #endif
}

export function openUnknownSourcesSettings(): boolean {
	// #ifdef APP-ANDROID
	try {
		const activity = UTSAndroid.getUniActivity();
		if (activity == null) return false;
		const pkgUri = Uri.parse(`package:${activity.getPackageName()}`);

		const tryStart = (intent: Intent): boolean => {
			try {
				intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
				activity.startActivity(intent);
				return true;
			} catch (_) {
				return false;
			}
		};

		if (Build.VERSION.SDK_INT >= 26) {
			if (tryStart(new Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, pkgUri))) {
				return true;
			}
			if (tryStart(new Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES))) {
				return true;
			}
			if (tryStart(new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, pkgUri))) {
				return true;
			}
			return tryStart(new Intent(Settings.ACTION_SECURITY_SETTINGS));
		}

		if (tryStart(new Intent(Settings.ACTION_SECURITY_SETTINGS))) {
			return true;
		}
		return tryStart(new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, pkgUri));
	} catch (_) {
		return false;
	}
	// #endif
	// #ifndef APP-ANDROID
	return false;
	// #endif
}
