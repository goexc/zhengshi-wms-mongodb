type PopupBackEntry = {
	id: number;
	pagePath: string;
	dismiss: () => void;
};

type PopupBackListener = () => void;

let nextPopupBackId = 0;
const popupBackStack: PopupBackEntry[] = [];
const popupBackListeners: PopupBackListener[] = [];

function notifyPopupBackListeners(): void {
	const snapshot = popupBackListeners.slice();
	for (let i = 0; i < snapshot.length; i++) {
		snapshot[i]();
	}
}

export function subscribePopupBack(listener: PopupBackListener): () => void {
	popupBackListeners.push(listener);
	return () => {
		const index = popupBackListeners.indexOf(listener);
		if (index >= 0) popupBackListeners.splice(index, 1);
	};
}

function normalizePopupPath(path: string): string {
	const trimmed = path.trim();
	if (trimmed == "") return "";
	const clean = trimmed.split("?")[0];
	return clean.startsWith("/") ? clean : "/" + clean;
}

export function registerPopupBack(dismiss: () => void, pagePath: string = ""): number {
	const id = ++nextPopupBackId;
	popupBackStack.push({
		id,
		pagePath: normalizePopupPath(pagePath),
		dismiss
	});
	notifyPopupBackListeners();
	return id;
}

export function unregisterPopupBack(id: number): void {
	if (id <= 0) return;
	for (let i = popupBackStack.length - 1; i >= 0; i--) {
		if (popupBackStack[i].id == id) {
			popupBackStack.splice(i, 1);
			notifyPopupBackListeners();
			return;
		}
	}
}

export function dismissActivePopup(pagePath: string = ""): boolean {
	const target = normalizePopupPath(pagePath);
	for (let i = popupBackStack.length - 1; i >= 0; i--) {
		const entry = popupBackStack[i];
		if (target == "" || entry.pagePath == "" || entry.pagePath == target) {
			popupBackStack.splice(i, 1);
			notifyPopupBackListeners();
			entry.dismiss();
			return true;
		}
	}
	return false;
}

export function hasActivePopup(pagePath: string = ""): boolean {
	const target = normalizePopupPath(pagePath);
	for (let i = popupBackStack.length - 1; i >= 0; i--) {
		const entry = popupBackStack[i];
		if (target == "" || entry.pagePath == "" || entry.pagePath == target) {
			return true;
		}
	}
	return false;
}

export function clearPopupBackForPage(pagePath: string): void {
	const target = normalizePopupPath(pagePath);
	if (target == "") return;
	let removed = false;
	for (let i = popupBackStack.length - 1; i >= 0; i--) {
		if (popupBackStack[i].pagePath == target) {
			popupBackStack.splice(i, 1);
			removed = true;
		}
	}
	if (removed) notifyPopupBackListeners();
}

export function resetPopupBackStack(): void {
	if (popupBackStack.length == 0) return;
	popupBackStack.splice(0, popupBackStack.length);
	notifyPopupBackListeners();
}
