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
