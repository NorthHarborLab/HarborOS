import { SolarDay } from "tyme4ts";
import type { LocalDateValue } from "./calendar";

export function dayLabel({ year, month, day }: LocalDateValue): string {
  // 日期网格使用公历，避开历法切换缺日和转换库支持范围之外的年份。
  if (year < 1583 || year > 9999) return "";
  const solar = SolarDay.fromYmd(year, month, day);
  const term = solar.getTermDay();
  if (term.getDayIndex() === 0) return term.getSolarTerm().getName();
  if (month === 12 && day === 25) return "圣诞节";
  const lunar = solar.getLunarDay();
  const festival = solar.getFestival()?.getName() ?? lunar.getFestival()?.getName();
  if (festival && festival.length <= 3) return festival;
  if (lunar.getDay() !== 1) return lunar.getName();
  return lunar.getLunarMonth().getName().replace("十一月", "冬月").replace("十二月", "腊月");
}
