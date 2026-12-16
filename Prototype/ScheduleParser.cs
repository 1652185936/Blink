using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Blink
{
    internal sealed class ScheduleMatch
    {
        public DateTime Day;
        public bool HasDate;
        public string Time;
        public string Source;
        public string Remainder;
    }

    internal static class ScheduleParser
    {
        const string Number = @"(?:[0-9]{1,2}|[零〇一二两三四五六七八九十]{1,3})";
        const string Date = @"(?<relative>大后天|后天|明天|今天|今日|明日|今晚|今早|明早|明晚|明晨|今晨)"
            + @"|(?<![每上下])(?<week>下下|下|本|这)?(?:个)?(?:周|星期|礼拜)(?<weekday>[一二三四五六日天1-7])"
            + @"|(?<![0-9A-Za-z_.-])(?<year>[0-9]{4})(?<sep>[-/])(?<month>[0-9]{1,2})\k<sep>(?<day>[0-9]{1,2})(?![0-9A-Za-z_/-])"
            + @"|(?<![0-9])(?:(?<year>[0-9]{4})年)?(?<month>" + Number + @")月(?<day>" + Number + @")[日号]";
        const string Clock = @"(?:(?<period>凌晨|清晨|早晨|早上|上午|中午|下午|傍晚|晚上|晚间|夜里)[ \t]*)?"
            + @"(?:(?<hour>[0-9]{1,2})[:：](?<minute>[0-9]{2})(?![0-9:：])"
            + @"|(?<hour>" + Number + @")(?:点(?!击|要求|建议|问题|意见)|时(?!间|长|候))"
            + @"(?:(?<minute>" + Number + @")分(?!钟)|(?<minute>[0-5][0-9])(?![0-9A-Za-z年月日号个份件项版组张人台套分页])"
            + @"|(?<part>半|一刻|三刻|整|钟))?)";
        // Consume URLs and paths as a whole so their date-like components stay literal.
        static readonly Regex Candidate = new Regex(
            @"(?<literal>(?:(?i:https?|ftp|file)://|www\.|[A-Za-z]:[\\/]|[\\/])[^\s，。；]+"
            + @"|(?:宽高比|比例|纵横比|长宽比|画幅)[ \t:：为]*[0-9]+[:：][0-9]+)"
            + @"|(?<date>" + Date + @")(?:[ \t]*" + Clock + @")?"
            + @"|(?<![0-9A-Za-z_.])(?<![0-9][:：])" + Clock,
            RegexOptions.CultureInvariant);

        internal static ScheduleMatch Parse(string text, DateTime now)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            foreach (Match match in Candidate.Matches(text))
            {
                var groups = match.Groups;
                if (groups["literal"].Success) continue;
                DateTime day;
                if (!TryDay(groups, now.Date, out day)) continue;
                string time = null;
                if (groups["hour"].Success && !TryTime(groups, out time)) continue;
                string left = text.Substring(0, match.Index);
                string right = text.Substring(match.Index + match.Length);
                bool beginClause = left.Length == 0 || char.IsWhiteSpace(left[left.Length - 1]) || "，,：:".IndexOf(left[left.Length - 1]) >= 0;
                left = left.TrimEnd(' ', '\t');
                right = right.TrimStart(' ', '\t');
                bool spaced = left.Length + right.Length + match.Length < text.Length;
                if (beginClause) right = right.TrimStart('，', ',', '：', ':', ' ', '\t');
                if (right.Length == 0) left = left.TrimEnd('，', ',', '：', ':', ' ', '\t');
                string join = left.Length > 0 && right.Length > 0 && !left.EndsWith("\n") && !right.StartsWith("\n") &&
                    (spaced || (char.IsDigit(left[left.Length - 1]) && char.IsDigit(right[0]))) ? " " : "";
                return new ScheduleMatch {
                    Day = day, Time = time, HasDate = groups["date"].Success,
                    Source = match.Value, Remainder = (left + join + right).Trim()
                };
            }
            return null;
        }

        static bool TryDay(GroupCollection g, DateTime today, out DateTime result)
        {
            result = today;
            if (g["month"].Success)
            {
                int month = Value(g["month"].Value), day = Value(g["day"].Value);
                bool exact = g["year"].Success;
                int year = exact ? Value(g["year"].Value) : today.Year;
                if (month < 1 || month > 12 || day < 1 || year < 1) return false;
                // A leap day without a year means its next occurrence.
                int end = exact ? year : Math.Min(9999, year + 8);
                for (; year <= end; year++)
                {
                    if (day > DateTime.DaysInMonth(year,month)) continue;
                    result = new DateTime(year,month,day,0,0,0,today.Kind);
                    if (exact || result >= today) return true;
                }
                return false;
            }
            int offset = 0;
            if (g["weekday"].Success)
            {
                string week = g["week"].Value;
                string weekday = g["weekday"].Value;
                int target = weekday == "日" || weekday == "天" ? 7 : Value(weekday);
                int current = ((int)today.DayOfWeek + 6) % 7 + 1;
                offset = target - current;
                if (week == "下下") offset += 14;
                else if (week == "下" || (week == "" && offset < 0)) offset += 7;
            }
            else
            {
                string relative = g["relative"].Value;
                if (relative.StartsWith("明",StringComparison.Ordinal)) offset = 1;
                else if (relative == "后天") offset = 2;
                else if (relative == "大后天") offset = 3;
            }
            if (offset > (DateTime.MaxValue.Date - today).Days) return false;
            result = today.AddDays(offset);
            return true;
        }

        static bool TryTime(GroupCollection g, out string time)
        {
            time = null;
            int hour = Value(g["hour"].Value);
            int minute = g["minute"].Success ? Value(g["minute"].Value) : 0;
            if (hour < 0 || hour > 23 || minute < 0 || minute > 59) return false;
            switch (g["part"].Value)
            {
                case "半": minute = 30; break;
                case "一刻": minute = 15; break;
                case "三刻": minute = 45; break;
            }
            string period = g["period"].Success ? g["period"].Value : g["relative"].Value;
            switch (period)
            {
                case "下午": case "傍晚": case "晚上": case "晚间": case "夜里": case "今晚": case "明晚":
                    if (hour < 12) hour += 12; break;
                case "中午": if (hour < 6) hour += 12; break;
                case "凌晨": if (hour == 12) hour = 0; break;
            }
            time = string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}",hour,minute);
            return true;
        }

        static int Value(string s)
        {
            int n;
            if (int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out n)) return n;
            const string digits = "零一二三四五六七八九";
            s = s.Replace('两','二').Replace('〇','零');
            if (s.Length == 1) return s == "十" ? 10 : digits.IndexOf(s[0]);
            if (s.Length == 2 && s[0] == '零') return digits.IndexOf(s[1]);
            int ten = s.IndexOf('十');
            if (ten < 0 || ten > 1 || s.Length > ten + 2) return -1;
            int tens = ten == 0 ? 1 : digits.IndexOf(s[0]);
            int units = ten == s.Length - 1 ? 0 : digits.IndexOf(s[ten + 1]);
            return tens > 0 && units >= 0 ? tens * 10 + units : -1;
        }
    }
}
