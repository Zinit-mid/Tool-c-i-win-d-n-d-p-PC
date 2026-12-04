using PCTool.Core.Framework;

namespace PCTool.Tests.Framework;

public class ElevationTests
{
    [Theory]
    [InlineData("abc", "abc")]
    [InlineData("", "\"\"")]
    [InlineData("a b", "\"a b\"")]
    [InlineData("C:\\Program Files\\", "\"C:\\Program Files\\\\\"")]
    [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
    [InlineData("a\\\\\"b", "\"a\\\\\\\\\\\"b\"")]
    [InlineData("C:\\x\\y", "C:\\x\\y")]
    public void Quote_FollowsWindowsRules(string input, string expected) => Assert.Equal(expected, Elevation.Quote(input));

    [Fact]
    public void JoinArgs_RoundTripsThroughWindowsParser()
    {
        var args = new[] { "--veloapp-updated", "0.1.2", "C:\\Users\\Minh Lợi\\a b\\", "x\"y" };
        var line = Elevation.JoinArgs(args);
        Assert.Equal(args, Parse(line));
    }

    // Bộ tách tham số theo đúng quy tắc CommandLineToArgvW (để test không cần Windows API).
    private static List<string> Parse(string s)
    {
        var res = new List<string>();
        int i = 0;
        while (i < s.Length)
        {
            while (i < s.Length && s[i] == ' ') i++;
            if (i >= s.Length) break;
            var cur = new System.Text.StringBuilder();
            bool quoted = false;
            while (i < s.Length && (quoted || s[i] != ' '))
            {
                int bs = 0;
                while (i < s.Length && s[i] == '\\') { bs++; i++; }
                if (i < s.Length && s[i] == '"')
                {
                    cur.Append('\\', bs / 2);
                    if (bs % 2 == 1) cur.Append('"'); else quoted = !quoted;
                    i++;
                }
                else cur.Append('\\', bs);
                if (i < s.Length && s[i] != '\\' && s[i] != '"' && (quoted || s[i] != ' ')) { cur.Append(s[i]); i++; }
            }
            res.Add(cur.ToString());
        }
        return res;
    }
}
