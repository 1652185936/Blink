using System;

namespace Blink
{
    internal static class ScheduleTests
    {
        // Tuesday
        static readonly DateTime Now = new DateTime(2026, 12, 15, 16, 36, 0);
        static int count;

        static void Expect(string text, string day, string time, string source, string remainder, bool hasDate = true)
        {
            var match = ScheduleParser.Parse(text, Now);
            if (match == null || match.HasDate != hasDate || match.Day.ToString("yyyy-MM-dd") != day ||
                match.Time != time || match.Source != source || match.Remainder != remainder)
            {
                throw new Exception(text + " -> " + (match == null ? "null" :
                    match.Day.ToString("yyyy-MM-dd") + "|" + match.Time + "|" + match.Source + "|" + match.Remainder));
            }
            count++;
        }

        internal static int Main()
        {
            try { RunChecks(); return 0; }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.GetBaseException().Message);
                return 1;
            }
        }

        static void RunChecks()
        {
            Expect("周五下午三点开会","2026-12-18","15:00","周五下午三点","开会");
            Expect("明天下午三点半产品评审","2026-12-16","15:30","明天下午三点半","产品评审");
            Expect("下周三 14:30 开会","2026-12-23","14:30","下周三 14:30","开会");
            Expect("今天去买菜","2026-12-15",null,"今天","去买菜");
            Expect("明天","2026-12-16",null,"明天","");
            Expect("后天 9:05","2026-12-17","09:05","后天 9:05","");
            Expect("明早八点","2026-12-16","08:00","明早八点","");
            Expect("今晚八点","2026-12-15","20:00","今晚八点","");
            Expect("这周一","2026-12-14",null,"这周一","");
            Expect("周一开会","2026-12-21",null,"周一","开会");
            Expect("周日买花","2026-12-20",null,"周日","买花");
            Expect("星期二下午两点一刻","2026-12-15","14:15","星期二下午两点一刻","");
            Expect("下个星期一上午十一点零五分见","2026-12-21","11:05","下个星期一上午十一点零五分","见");
            Expect("10月2日去玩","2027-10-02",null,"10月2日","去玩");
            Expect("2026-12-23 21:40 取快递","2026-12-23","21:40","2026-12-23 21:40","取快递");
            Expect("3月5号，出发","2027-03-05",null,"3月5号","出发");
            Expect("二月二十九日","2028-02-29",null,"二月二十九日","");
            Expect("2026年2月1日","2026-02-01",null,"2026年2月1日","");
            Expect("下午3点","2026-12-15","15:00","下午3点","",false);
            Expect("15:30开会","2026-12-15","15:30","15:30","开会",false);
            Expect("开会 15：30","2026-12-15","15:30","15：30","开会",false);
            Expect("1. 项目2 周五下午3点 会议室307","2026-12-18","15:00","周五下午3点","1. 项目2 会议室307");
            Expect("10. 周五9点30分，交付V2.1","2026-12-18","09:30","周五9点30分","10. 交付V2.1");
            Expect("1. 明天拿3号柜的2份包裹","2026-12-16",null,"明天","1. 拿3号柜的2份包裹");
            Expect("整理文档\n下周四，发给甲方","2026-12-24",null,"下周四","整理文档\n发给甲方");
            Expect("今晚8点在3号门集合","2026-12-15","20:00","今晚8点","在3号门集合");
            Expect("明天9点30开会","2026-12-16","09:30","明天9点30","开会");
            Expect("周五9点12人参加","2026-12-18","09:00","周五9点","12人参加");
            Expect("开会：15:30","2026-12-15","15:30","15:30","开会",false);
            Expect("https://x.example/2026-12-16  明天发布","2026-12-16",null,"明天","https://x.example/2026-12-16 发布");
            foreach (string text in new[] { null,"","明信片寄给朋友","2. 海报 A+ 适配 1920x1080 16:9","宽度1920:1080",
                    "9:72","25:00","2026-02-29","2026-13-08","13月9日","2026年2月30日","照片宽高比 16:10",
                    "https://foo.example/周五/2026-12-22","https://x.cn?time=13:30",@"D:\works\2026-12-23\icons",
                    @"C:\明天清单.txt","12:32:10","3点建议","3.14","3小时","整理编号120:30" })
            {
                if (ScheduleParser.Parse(text,Now) != null) throw new Exception("False positive: " + text);
                count++;
            }
            Console.WriteLine("Passed " + count + " schedule parser checks");
        }
    }
}
