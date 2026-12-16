using System;
using System.IO;
using System.Linq;

namespace Blink
{
    internal static class ReferencesTest
    {
        static int count;

        static void Expect(string input, params string[] expected)
        {
            var found = ReferenceParser.Find(input).Select(t => t.Text).ToArray();
            if (!found.SequenceEqual(expected))
                throw new Exception(input + " => " + string.Join(" | ", found));
            count++;
        }

        internal static void Main()
        {
            Expect(null);
            Expect("下午 3:15 见，带上 A4 纸");
            Expect("参考：https://example.com/相册?a=1&b=2#周末，之后再聊。", "https://example.com/相册?a=1&b=2#周末");
            Expect("（HTTPS://Example.com）、http://localhost:8080/a.", "HTTPS://Example.com", "http://localhost:8080/a");
            Expect("[说明](https://example.org/Page_(A))", "https://example.org/Page_(A)");
            Expect("http://[::1]:8000", "http://[::1]:8000");
            Expect("https://example.com?a=https://example.org", "https://example.com?a=https://example.org");
            Expect("https://example.org https://example.org", "https://example.org");
            Expect(@"目录 D:\My Projects\周末摄影，备用 E:/Backup/照片。", @"D:\My Projects\周末摄影", "E:/Backup/照片");
            Expect(@"测试 “D:\设计，海报\初稿 (1).pdf” 和 ""D:\A, B\素材""", @"D:\设计，海报\初稿 (1).pdf", @"D:\A, B\素材");
            Expect(@"C:\Projects\a.txt D:\My Folder https://example.com", @"C:\Projects\a.txt", @"D:\My Folder", "https://example.com");
            Expect("C:\\\nhttps://example.com\nF:\\当天.txt", @"C:\", "https://example.com", @"F:\当天.txt");
            Expect("ftp://example.com file:///D:/私人记录.txt javascript:alert(0) mailto:a@example.org");
            Expect(@"\\server\share\file.txt \\?\C:\test.txt ..\folder C:test.txt");
            Expect("https:// https:///missing https://alice@example.com https://bad:abcd");
            Expect(@"https://example.org\@other.example");
            Expect(@"C:\photos\*.jpg");
            Expect(@"D:\report.txt:secret");

            // Inspect launch parameters without loading any user file or making requests.
            foreach (string ext in new[] { "exe", "cmd", "lnk", "ps1", "pdf" })
            {
                string path = @"C:\Test Folder\包装." + ext;
                var plan = ReferenceParser.Find(path).Single().StartInfo(false);
                if (plan.UseShellExecute || Path.GetFileName(plan.FileName) != "explorer.exe" ||
                    plan.Arguments != "/select,\"" + path + "\"") throw new Exception("Unsafe file selection");
                count++;
            }
            var folder = ReferenceParser.Find(@"D:\My Projects").Single().StartInfo(true);
            if (folder.UseShellExecute || folder.Arguments != "\"D:\\My Projects\"") throw new Exception("Folder launch");
            var web = ReferenceParser.Find("https://example.com/path?q=1").Single().StartInfo(false);
            if (!web.UseShellExecute || web.FileName != "https://example.com/path?q=1") throw new Exception("Web launch");
            Console.WriteLine("Passed " + (count+2) + " reference checks");
        }
    }
}
