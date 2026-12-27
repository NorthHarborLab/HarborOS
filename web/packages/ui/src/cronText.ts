import { createTranslator } from "./locale";

const messages = {
  five: {
    "zh-CN": "每 5 分钟",
    "en-US": "Every 5 minutes",
  },
  quarter: {
    "zh-CN": "每 15 分钟",
    "en-US": "Every 15 minutes",
  },
  half: {
    "zh-CN": "每 30 分钟",
    "en-US": "Every 30 minutes",
  },
  hourly: {
    "zh-CN": "每小时整点",
    "en-US": "On the hour",
  },
  dailyTwo: {
    "zh-CN": "每天 02:00",
    "en-US": "Daily at 02:00",
  },
  dailyThree: {
    "zh-CN": "每天 03:00",
    "en-US": "Daily at 03:00",
  },
  monday: {
    "zh-CN": "每周一 03:00",
    "en-US": "Mondays at 03:00",
  },
  first: {
    "zh-CN": "每月 1 日 03:00",
    "en-US": "First day of the month at 03:00",
  },
  missing: {
    "zh-CN": "{0}字段不能为空",
    "en-US": "{0} cannot be empty",
  },
  unsupported: {
    "zh-CN": "{0}字段不支持 ?",
    "en-US": "{0} does not support ?",
  },
  badFormat: {
    "zh-CN": "{0}字段格式无效",
    "en-US": "Invalid format for {0}",
  },
  badStep: {
    "zh-CN": "{0}字段步长语法无效：{1}",
    "en-US": "Invalid step syntax in {0}: {1}",
  },
  positive: {
    "zh-CN": "{0}字段步长须为正整数：{1}",
    "en-US": "Step in {0} must be a positive integer: {1}",
  },
  badRange: {
    "zh-CN": "{0}字段范围无效：{1}",
    "en-US": "Invalid range in {0}: {1}",
  },
  badValue: {
    "zh-CN": "{0}字段包含无效取值：{1}",
    "en-US": "Invalid value in {0}: {1}",
  },
  outside: {
    "zh-CN": "{0}字段超出有效范围（{1}-{2}）：{3}",
    "en-US": "{0} outside range ({1}-{2}): {3}",
  },
  empty: {
    "zh-CN": "Cron 表达式不能为空",
    "en-US": "Cron expression cannot be empty",
  },
  unixCount: {
    "zh-CN": "Cron 表达式须包含 5 段或 6 段字段",
    "en-US": "Cron expression must have 5 or 6 fields",
  },
  quartzCount: {
    "zh-CN": "Cron 表达式必须为 5 段标准格式或 6/7 段 Quartz 格式",
    "en-US": "Use 5 standard fields or 6/7 Quartz fields",
  },
  bothUnknown: {
    "zh-CN": "Quartz Cron 的日期与星期字段不能同时为 ?",
    "en-US": "Day of month and day of week cannot both be ?",
  },
  daily: {
    "zh-CN": "每天",
    "en-US": "Every day",
  },
  weekdays: {
    "zh-CN": "工作日",
    "en-US": "Weekdays",
  },
  weekend: {
    "zh-CN": "周末",
    "en-US": "Weekends",
  },
  invalid: {
    "zh-CN": "Cron 表达式无效",
    "en-US": "Invalid Cron expression",
  },
  minuteStep: {
    "zh-CN": "每 {0} 分钟执行一次",
    "en-US": "Every {0} minutes",
  },
  hourStep: {
    "zh-CN": "每 {0} 小时整点执行一次",
    "en-US": "Every {0} hours on the hour",
  },
  atMinute: {
    "zh-CN": "每 {0} 小时的第 {1} 分执行",
    "en-US": "Every {0} hours at minute {1}",
  },
  everyHour: {
    "zh-CN": "每小时整点执行一次",
    "en-US": "Every hour on the hour",
  },
  atTime: {
    "zh-CN": "每天 {0} 执行",
    "en-US": "Daily at {0}",
  },
  onDays: {
    "zh-CN": "{0} {1} 执行",
    "en-US": "{0} at {1}",
  },
  lastOfMonth: {
    "zh-CN": "每月最后一天 {0} 执行",
    "en-US": "Last day of each month at {0}",
  },
  dayOfMonth: {
    "zh-CN": "每月 {0} 日 {1} 执行",
    "en-US": "Day {0} of each month at {1}",
  },
  yearly: {
    "zh-CN": "每年 {0} 月 {1} 日 {2} 执行",
    "en-US": "Every year on {0}/{1} at {2}",
  },
  yearlyDays: {
    "zh-CN": "每年 {0} 月指定日期 {1} 执行",
    "en-US": "Selected dates in month {0} at {1} every year",
  },
  months: {
    "zh-CN": "{0} 月",
    "en-US": "Month {0}",
  },
  last: {
    "zh-CN": "最后一天",
    "en-US": "Last day",
  },
  days: {
    "zh-CN": "{0} 日",
    "en-US": "Day {0}",
  },
  hours: {
    "zh-CN": "{0} 时",
    "en-US": "Hour {0}",
  },
  minutes: {
    "zh-CN": "{0} 分",
    "en-US": "Minute {0}",
  },
  seconds: {
    "zh-CN": "{0} 秒",
    "en-US": "Second {0}",
  },
  summary: {
    "zh-CN": "按计划于 {0} 触发",
    "en-US": "Scheduled for {0}",
  },
  custom: {
    "zh-CN": "按自定义 Cron 表达式触发",
    "en-US": "Custom Cron schedule",
  },
  second: {
    "zh-CN": "秒",
    "en-US": "Seconds",
  },
  minute: {
    "zh-CN": "分钟",
    "en-US": "Minutes",
  },
  hour: {
    "zh-CN": "小时",
    "en-US": "Hours",
  },
  day: {
    "zh-CN": "日期",
    "en-US": "Day of month",
  },
  month: {
    "zh-CN": "月份",
    "en-US": "Month",
  },
  weekday: {
    "zh-CN": "星期",
    "en-US": "Day of week",
  },
  year: {
    "zh-CN": "年份",
    "en-US": "Year",
  },
};
const translate = createTranslator(messages);

/** 先选用当前语言的句型, 再按索引填入用户输入的字段, 不重复解释参数中的占位符。 */
export function cronText(key: keyof typeof messages, ...values: (string | number | undefined)[]) {
  return translate(key).replace(/\{(\d+)\}/g, (_, index: string) =>
    String(values[Number(index)] ?? ""),
  );
}
