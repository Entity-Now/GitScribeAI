using System.Text;
using System.Text.RegularExpressions;

namespace GitScribeAI.Core.Analysis;

/// <summary>
/// 从 diff 中提取关键标识符与疑似重命名，供 Prompt 强制保留原文。
/// </summary>
public static partial class DiffTermExtractor
{
    /// <summary>
    /// 生成注入 Prompt 的「关键名词」段落；优先重命名，少量高价值标识符；无内容时返回空。
    /// </summary>
    public static string BuildTermsHint(string? diff, int maxItems = 10)
    {
        if (string.IsNullOrWhiteSpace(diff))
            return string.Empty;

        var removed = new HashSet<string>(StringComparer.Ordinal);
        var added = new HashSet<string>(StringComparer.Ordinal);
        var renames = new List<(string Old, string New)>();

        var lines = diff.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        string? lastMinus = null;

        foreach (var raw in lines)
        {
            if (raw.Length == 0) continue;
            if (raw.StartsWith("+++", StringComparison.Ordinal) || raw.StartsWith("---", StringComparison.Ordinal))
                continue;
            if (raw.StartsWith("diff ", StringComparison.Ordinal) || raw.StartsWith("index ", StringComparison.Ordinal)
                || raw.StartsWith("@@", StringComparison.Ordinal))
            {
                lastMinus = null;
                continue;
            }

            if (raw[0] == '-')
            {
                var body = raw[1..];
                CollectIdentifiers(body, removed);
                lastMinus = body;
            }
            else if (raw[0] == '+')
            {
                var body = raw[1..];
                CollectIdentifiers(body, added);

                if (lastMinus is not null)
                {
                    var oldIds = ExtractOrdered(lastMinus);
                    var newIds = ExtractOrdered(body);
                    if (oldIds.Count > 0 && newIds.Count > 0
                        && Math.Abs(oldIds.Count - newIds.Count) <= 1
                        && LineShapeSimilar(lastMinus, body))
                    {
                        foreach (var o in oldIds)
                        {
                            if (newIds.Contains(o)) continue;
                            foreach (var n in newIds)
                            {
                                if (oldIds.Contains(n)) continue;
                                if (LooksLikeRenamePair(o, n) && IsHighValueIdentifier(o) && IsHighValueIdentifier(n))
                                    renames.Add((o, n));
                            }
                        }
                    }
                }

                lastMinus = null;
            }
            else
            {
                lastMinus = null;
            }
        }

        var sb = new StringBuilder();
        var renamesDistinct = renames
            .Distinct()
            .Where(r => r.Old != r.New && !IsNoiseIdentifier(r.Old) && !IsNoiseIdentifier(r.New))
            .Take(Math.Max(3, maxItems / 2))
            .ToList();

        if (renamesDistinct.Count > 0)
        {
            sb.AppendLine("疑似重命名（摘要中建议写成 `旧` → `新`，勿翻译）：");
            foreach (var (o, n) in renamesDistinct)
                sb.AppendLine($"- `{o}` → `{n}`");
        }

        // 仅保留少量高价值、非 DTO 噪音的新增/删除名
        var terms = onlyHighValue(removed, added)
            .Where(t => renamesDistinct.All(r => r.Old != t && r.New != t))
            .Take(Math.Max(2, maxItems / 2))
            .ToList();

        if (terms.Count > 0)
        {
            if (sb.Length > 0) sb.AppendLine();
            sb.AppendLine("可选业务标识符（仅必要时引用 1 个，勿堆砌）：");
            foreach (var t in terms)
                sb.AppendLine($"- `{t}`");
        }

        if (sb.Length == 0)
            return "（无高价值重命名；请用业务语言概括，不要罗列文件/DTO）";

        sb.AppendLine();
        sb.AppendLine("提醒：不要在摘要中写源码路径或文件名。");
        return sb.ToString().TrimEnd();

        static IEnumerable<string> onlyHighValue(HashSet<string> rem, HashSet<string> add)
        {
            // 优先两侧非对称且高价值的名字
            var candidates = rem.Where(x => !add.Contains(x))
                .Concat(add.Where(x => !rem.Contains(x)))
                .Where(IsHighValueIdentifier)
                .Where(x => !IsNoiseIdentifier(x));
            return candidates.Distinct(StringComparer.Ordinal);
        }
    }

    private static void CollectIdentifiers(string line, HashSet<string> side)
    {
        foreach (Match m in IdentRegex().Matches(line))
        {
            var id = m.Value;
            if (!IsUsefulIdentifier(id)) continue;
            side.Add(id);
        }
    }

    private static List<string> ExtractOrdered(string line)
    {
        var list = new List<string>();
        foreach (Match m in IdentRegex().Matches(line))
        {
            if (IsUsefulIdentifier(m.Value))
                list.Add(m.Value);
        }
        return list;
    }

    private static bool LineShapeSimilar(string a, string b)
    {
        // 去掉标识符后比较骨架
        var sa = IdentRegex().Replace(a, "#");
        var sb = IdentRegex().Replace(b, "#");
        if (sa.Length == 0 || sb.Length == 0) return false;
        var ratio = (double)Math.Min(sa.Length, sb.Length) / Math.Max(sa.Length, sb.Length);
        return ratio >= 0.7 && LevenshteinLite(sa, sb) <= Math.Max(4, Math.Min(sa.Length, sb.Length) / 5);
    }

    private static bool LooksLikeRenamePair(string a, string b)
    {
        if (a.Equals(b, StringComparison.Ordinal)) return false;
        if (a.Length < 3 || b.Length < 3) return false;
        // 同前缀/同后缀/编辑距离近
        if (a.StartsWith(b, StringComparison.Ordinal) || b.StartsWith(a, StringComparison.Ordinal))
            return true;
        if (a.EndsWith(b, StringComparison.Ordinal) || b.EndsWith(a, StringComparison.Ordinal))
            return true;
        return LevenshteinLite(a, b) <= Math.Max(3, Math.Min(a.Length, b.Length) / 3);
    }

    private static bool IsUsefulIdentifier(string id)
    {
        if (id.Length < 3 || id.Length > 64) return false;
        if (Keywords.Contains(id)) return false;
        if (id.Contains('.') || id.Contains('/') || id.Contains('\\')) return false;
        var hasUpper = id.Any(char.IsUpper);
        var hasUnderscore = id.Contains('_');
        if (!hasUpper && !hasUnderscore && id.Length < 5) return false;
        return true;
    }

    /// <summary>更适合出现在发布说明中的名字（属性/领域词/服务，而非 DTO 后缀噪音）。</summary>
    private static bool IsHighValueIdentifier(string id)
    {
        if (!IsUsefulIdentifier(id) || IsNoiseIdentifier(id)) return false;
        // 纯后缀样板名：ProductCommentCreateInput 等降权（除非是重命名对）
        if (NoiseSuffixes.Any(s => id.EndsWith(s, StringComparison.Ordinal)))
            return false;
        return id.Any(char.IsUpper);
    }

    private static bool IsNoiseIdentifier(string id)
    {
        if (id.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
            || id.EndsWith(".vue", StringComparison.OrdinalIgnoreCase)
            || id.EndsWith(".tsx", StringComparison.OrdinalIgnoreCase)
            || id.EndsWith(".ts", StringComparison.OrdinalIgnoreCase)
            || id.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
            return true;

        // 常见样板后缀：发布说明里通常不该成串出现
        if (NoiseSuffixes.Any(s => id.EndsWith(s, StringComparison.Ordinal)))
            return true;

        if (id.Equals("DateTime", StringComparison.Ordinal)
            || id.Equals("String", StringComparison.Ordinal)
            || id.Equals("Task", StringComparison.Ordinal)
            || id.Equals("List", StringComparison.Ordinal)
            || id.Equals("Entity", StringComparison.Ordinal))
            return true;

        return false;
    }

    private static readonly string[] NoiseSuffixes =
    [
        "Dto", "DTO", "Input", "Output", "Request", "Response",
        "Entity", "Model", "ViewModel", "VM", "Args", "Options",
        "Extensions", "Extension", "Helper", "Utils", "Util"
    ];

    private static int LevenshteinLite(string a, string b)
    {
        if (a == b) return 0;
        if (a.Length == 0) return b.Length;
        if (b.Length == 0) return a.Length;
        // 限制长度避免大开销
        if (a.Length > 64 || b.Length > 64) return 99;
        var prev = Enumerable.Range(0, b.Length + 1).ToArray();
        var cur = new int[b.Length + 1];
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "var", "let", "const", "new", "this", "base", "null", "true", "false",
        "void", "int", "long", "bool", "string", "object", "class", "struct",
        "public", "private", "protected", "internal", "static", "async", "await",
        "return", "if", "else", "for", "foreach", "while", "switch", "case",
        "break", "continue", "using", "namespace", "import", "export", "from",
        "function", "def", "self", "None", "True", "False", "type", "interface",
        "override", "virtual", "abstract", "get", "set", "value", "typeof",
        "nameof", "when", "where", "select", "from", "into", "join"
    };

    [GeneratedRegex(@"\b[A-Za-z_][A-Za-z0-9_]{2,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex IdentRegex();
}
