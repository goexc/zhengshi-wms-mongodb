// 统一按 Asia/Shanghai（UTC+8）业务自然日格式化 Unix 秒时间戳，避免跨时区浏览器显示偏差
const BEIJING_OFFSET_SECONDS = 8 * 3600;

const pad2 = (value: number): string => String(value).padStart(2, "0");

const toBeijingParts = (timestamp: number) => {
  const date = new Date((timestamp + BEIJING_OFFSET_SECONDS) * 1000);
  return {
    year: date.getUTCFullYear(),
    month: pad2(date.getUTCMonth() + 1),
    day: pad2(date.getUTCDate()),
    hours: pad2(date.getUTCHours()),
    minutes: pad2(date.getUTCMinutes()),
    seconds: pad2(date.getUTCSeconds()),
  };
};

export const TimeFormat = (timestamp: number) => {
  if (!Number.isFinite(timestamp) || timestamp <= 0) {
    return "-";
  }
  const p = toBeijingParts(timestamp);
  return `${p.year}-${p.month}-${p.day} ${p.hours}:${p.minutes}:${p.seconds}`;
};

export const DateFormat = (timestamp: number) => {
  if (!Number.isFinite(timestamp) || timestamp <= 0) {
    return "-";
  }
  const p = toBeijingParts(timestamp);
  return `${p.year}-${p.month}-${p.day}`;
};

export const beijingNowUnix = (): number => Math.floor(Date.now() / 1000);

export const beijingStartOfDayUnix = (nowMs = Date.now()): number => {
  const shifted = new Date(nowMs + BEIJING_OFFSET_SECONDS * 1000);
  const utcMidnightMs = Date.UTC(
    shifted.getUTCFullYear(),
    shifted.getUTCMonth(),
    shifted.getUTCDate(),
  );
  return Math.floor(utcMidnightMs / 1000) - BEIJING_OFFSET_SECONDS;
};

export const beijingEndOfDayUnix = (nowMs = Date.now()): number =>
  beijingStartOfDayUnix(nowMs) + 86399;

export const beijingStartOfMonthUnix = (nowMs = Date.now()): number => {
  const shifted = new Date(nowMs + BEIJING_OFFSET_SECONDS * 1000);
  const utcMonthStartMs = Date.UTC(
    shifted.getUTCFullYear(),
    shifted.getUTCMonth(),
    1,
  );
  return Math.floor(utcMonthStartMs / 1000) - BEIJING_OFFSET_SECONDS;
};

export const beijingSubtractMonthsStartUnix = (
  months: number,
  nowMs = Date.now(),
): number => {
  const shifted = new Date(nowMs + BEIJING_OFFSET_SECONDS * 1000);
  const utcMs = Date.UTC(
    shifted.getUTCFullYear(),
    shifted.getUTCMonth() - months,
    shifted.getUTCDate(),
  );
  return Math.floor(utcMs / 1000) - BEIJING_OFFSET_SECONDS;
};

export const beijingMonthCode = (nowMs = Date.now()): string => {
  const p = toBeijingParts(Math.floor(nowMs / 1000));
  return `${p.year}${p.month}`;
};

export const beijingDateCode = (timestamp: number): string => {
  if (!Number.isFinite(timestamp) || timestamp <= 0) {
    return "";
  }
  const p = toBeijingParts(timestamp);
  return `${p.year}${p.month}${p.day}`;
};

export const parseBeijingDateStartUnix = (ymd?: string | null): number => {
  const parts = String(ymd || "").trim().split("-");
  if (parts.length !== 3) return 0;
  const year = Number(parts[0]);
  const month = Number(parts[1]);
  const day = Number(parts[2]);
  if (
    !Number.isInteger(year) ||
    !Number.isInteger(month) ||
    !Number.isInteger(day) ||
    month < 1 ||
    month > 12 ||
    day < 1 ||
    day > 31
  ) {
    return 0;
  }
  const utcDate = new Date(Date.UTC(year, month - 1, day, 0, 0, 0));
  if (
    utcDate.getUTCFullYear() !== year ||
    utcDate.getUTCMonth() !== month - 1 ||
    utcDate.getUTCDate() !== day
  ) {
    return 0;
  }
  return Math.floor(utcDate.getTime() / 1000) - BEIJING_OFFSET_SECONDS;
};

export const parseBeijingDateEndUnix = (ymd?: string | null): number => {
  const start = parseBeijingDateStartUnix(ymd);
  return start > 0 ? start + 86399 : 0;
};
