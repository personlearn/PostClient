using System.Text;

namespace PostClient.Core.Curl;

/// <summary>
/// 把 shell 风格的命令行切分为参数列表。
/// 兼容 bash（单引号/双引号/反斜杠续行/$'...'）、Windows cmd（^ 续行）以及 PowerShell（反引号续行）。
/// </summary>
public static class ShellTokenizer
{
    public static List<string> Tokenize(string input)
    {
        var tokens = new List<string>();
        var sb = new StringBuilder();
        bool hasToken = false;
        int i = 0, n = input.Length;

        void Flush()
        {
            if (!hasToken) return;
            tokens.Add(sb.ToString());
            sb.Clear();
            hasToken = false;
        }

        void Append(char c)
        {
            sb.Append(c);
            hasToken = true;
        }

        while (i < n)
        {
            char c = input[i];

            if (c == '\r') { i++; continue; }
            if (c == '\n' || char.IsWhiteSpace(c)) { Flush(); i++; continue; }

            // 反斜杠：续行或转义
            if (c == '\\')
            {
                if (i + 1 < n && (input[i + 1] == '\n' || input[i + 1] == '\r'))
                {
                    i = SkipNewline(input, i + 1);
                    continue;
                }
                if (i + 1 < n) { Append(input[i + 1]); i += 2; continue; }
                i++;
                continue;
            }

            // Windows cmd 的 ^：行尾表示续行；否则作为转义前缀跳过（让下一个字符按正常规则处理，如 ^" 视作引号）
            if (c == '^')
            {
                if (IsLineEndContinuation(input, i + 1)) { i = SkipNewline(input, i + 1); continue; }
                i++;
                continue;
            }

            // PowerShell 的反引号续行
            if (c == '`' && IsLineEndContinuation(input, i + 1))
            {
                i = SkipNewline(input, i + 1);
                continue;
            }

            // $'...' ANSI-C 引用
            if (c == '$' && i + 1 < n && input[i + 1] == '\'')
            {
                i += 2;
                hasToken = true;
                while (i < n && input[i] != '\'')
                {
                    if (input[i] == '\\' && i + 1 < n) i = ReadAnsiEscape(input, i, sb);
                    else { sb.Append(input[i]); i++; }
                }
                if (i < n) i++; // 结束引号
                continue;
            }

            // $"..." 本地化字符串，按双引号处理
            if (c == '$' && i + 1 < n && input[i + 1] == '"') { i++; continue; }

            if (c == '\'')
            {
                i++;
                hasToken = true;
                while (i < n && input[i] != '\'')
                {
                    if (input[i] == '\r') { i++; continue; }
                    sb.Append(input[i]);
                    i++;
                }
                if (i < n) i++; // 结束引号
                continue;
            }

            if (c == '"')
            {
                i++;
                hasToken = true;
                bool closedByCaret = false;
                while (i < n && input[i] != '"')
                {
                    char d = input[i];
                    // cmd 风格的结束引号 ^"（后面是空白或结尾）
                    if (d == '^' && i + 1 < n && input[i + 1] == '"' &&
                        (i + 2 >= n || char.IsWhiteSpace(input[i + 2])))
                    {
                        i += 2;
                        closedByCaret = true;
                        break;
                    }
                    if (d == '\r') { i++; continue; }
                    if (d == '\\' && i + 1 < n)
                    {
                        char e = input[i + 1];
                        if (e == '\n' || e == '\r') { i = SkipNewline(input, i + 1); continue; }
                        if (e == '"' || e == '\\' || e == '$' || e == '`') { sb.Append(e); i += 2; continue; }
                        sb.Append(d);
                        i++;
                        continue;
                    }
                    sb.Append(d);
                    i++;
                }
                if (!closedByCaret && i < n) i++; // 结束引号
                continue;
            }

            Append(c);
            i++;
        }

        Flush();
        return tokens;
    }

    private static bool IsLineEndContinuation(string s, int idx) =>
        idx < s.Length && (s[idx] == '\n' || s[idx] == '\r');

    private static int SkipNewline(string s, int idx)
    {
        if (idx < s.Length && s[idx] == '\r') idx++;
        if (idx < s.Length && s[idx] == '\n') idx++;
        return idx;
    }

    private static int ReadAnsiEscape(string s, int i, StringBuilder sb)
    {
        int n = s.Length;
        if (i + 1 >= n) { sb.Append('\\'); return i + 1; }
        char e = s[i + 1];

        int ReadHex(int start, int maxDigits)
        {
            int p = start, digits = 0, value = 0;
            while (p < n && digits < maxDigits && Uri.IsHexDigit(s[p]))
            {
                value = value * 16 + Convert.ToInt32(s[p].ToString(), 16);
                p++;
                digits++;
            }
            if (digits > 0) sb.Append((char)value);
            return p;
        }

        switch (e)
        {
            case 'a': sb.Append('\a'); return i + 2;
            case 'b': sb.Append('\b'); return i + 2;
            case 'e':
            case 'E': sb.Append('\u001b'); return i + 2;
            case 'f': sb.Append('\f'); return i + 2;
            case 'n': sb.Append('\n'); return i + 2;
            case 'r': sb.Append('\r'); return i + 2;
            case 't': sb.Append('\t'); return i + 2;
            case 'v': sb.Append('\v'); return i + 2;
            case '\\': sb.Append('\\'); return i + 2;
            case '\'': sb.Append('\''); return i + 2;
            case '"': sb.Append('"'); return i + 2;
            case '?': sb.Append('?'); return i + 2;
            case 'x': return ReadHex(i + 2, 2);
            case 'u':
            {
                int p = ReadHex(i + 2, 4);
                return p;
            }
            case 'U':
            {
                int p = i + 2, digits = 0, value = 0;
                while (p < n && digits < 8 && Uri.IsHexDigit(s[p]))
                {
                    value = value * 16 + Convert.ToInt32(s[p].ToString(), 16);
                    p++;
                    digits++;
                }
                if (digits > 0 && value <= 0x10FFFF) sb.Append(char.ConvertFromUtf32(value));
                return p;
            }
            case 'c':
                if (i + 2 < n)
                {
                    sb.Append((char)(s[i + 2] & 0x1F));
                    return i + 3;
                }
                sb.Append('\\');
                sb.Append('c');
                return i + 2;
            default:
                if (e is >= '0' and <= '7')
                {
                    int p = i + 1, digits = 0, value = 0;
                    while (p < n && digits < 3 && s[p] is >= '0' and <= '7')
                    {
                        value = value * 8 + (s[p] - '0');
                        p++;
                        digits++;
                    }
                    sb.Append((char)value);
                    return p;
                }
                sb.Append('\\');
                sb.Append(e);
                return i + 2;
        }
    }
}