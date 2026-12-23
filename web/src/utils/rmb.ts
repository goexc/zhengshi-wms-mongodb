import NP from "number-precision";

const CN_DIGITS = ["零", "壹", "贰", "叁", "肆", "伍", "陆", "柒", "捌", "玖"];
const CN_RADICES = ["", "拾", "佰", "仟"];
const CN_BIG_UNITS = ["", "万", "亿", "兆"];

/**
 * 将人民币金额转换为中文财务大写（精确到分）。
 * 例如：1234.56 -> 壹仟贰佰叁拾肆元伍角陆分，100 -> 壹佰元整
 */
export function amountToChineseUppercase(amount: number): string {
  if (!Number.isFinite(amount)) {
    return "-";
  }
  const rounded = NP.round(amount, 2);
  if (rounded === 0) {
    return "零元整";
  }

  const isNegative = rounded < 0;
  const absCents = Math.round(Math.abs(rounded) * 100);
  const integerPart = Math.floor(absCents / 100);
  const jiao = Math.floor((absCents % 100) / 10);
  const fen = absCents % 10;

  let intResult = "";
  if (integerPart > 0) {
    const intStr = String(integerPart);
    let zeroCount = 0;
    const len = intStr.length;
    for (let i = 0; i < len; i++) {
      const n = Number(intStr[i]);
      const p = len - i - 1;
      const q = Math.floor(p / 4);
      const m = p % 4;
      if (n === 0) {
        zeroCount++;
      } else {
        if (zeroCount > 0) {
          intResult += CN_DIGITS[0];
        }
        zeroCount = 0;
        intResult += CN_DIGITS[n] + CN_RADICES[m];
      }
      if (m === 0 && zeroCount < 4) {
        intResult += CN_BIG_UNITS[q];
      }
    }
    intResult += "元";
  }

  let decResult = "";
  if (jiao === 0 && fen === 0) {
    decResult = "整";
  } else {
    if (jiao > 0) {
      decResult += `${CN_DIGITS[jiao]}角`;
    } else if (integerPart > 0 && fen > 0) {
      decResult += "零";
    }
    if (fen > 0) {
      decResult += `${CN_DIGITS[fen]}分`;
    } else {
      decResult += "整";
    }
  }

  return `${isNegative ? "负" : ""}${intResult}${decResult}`;
}
