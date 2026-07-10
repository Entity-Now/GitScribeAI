using System.Diagnostics;
using System.Text;
using GitScribeAI.Core.Abstractions;
using GitScribeAI.Core.Models;

namespace GitScribeAI.Infrastructure.Git;

/// <summary>
/// 通过 Git CLI 提取 commit、tag 与 diff。使用 ProcessStartInfo.ArgumentList 参数化传参。
/// </summary>
public sealed class GitCliService : IGitService
{
    private readonly IDiffTruncator _diffTruncator;

    public GitCliService(IDiffTruncator diffTruncator)
    {
        _diffTruncator = diffTruncator;
    }

    public async Task<bool> IsGitRepositoryAsync(string path, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            return false;

        var (exit, stdout, _) = await RunGitAsync(path, ["rev-parse", "--is-inside-work-tree"], cancellationToken)
            .ConfigureAwait(false);

        return exit == 0 && stdout.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<IReadOnlyList<GitCommitInfo>> ListCommitsAsync(
        string repositoryPath,
        int maxCount = 200,
        bool excludeMerges = true,
        string? sinceRef = null,
        string? untilRef = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryPath);

        if (!await IsGitRepositoryAsync(repositoryPath, cancellationToken).ConfigureAwait(false))
            throw new InvalidOperationException($"路径不是有效的 Git 仓库：{repositoryPath}");

        var args = new List<string>
        {
            "log",
            "--date=iso-strict",
            "--pretty=format:%H%x1f%h%x1f%an%x1f%ae%x1f%aI%x1f%s%x1f%b%x1e"
        };

        if (excludeMerges)
            args.Add("--no-merges");

        args.Add($"-n{Math.Clamp(maxCount, 1, 1000)}");

        if (!string.IsNullOrWhiteSpace(sinceRef) && !string.IsNullOrWhiteSpace(untilRef))
            args.Add($"{sinceRef}..{untilRef}");
        else if (!string.IsNullOrWhiteSpace(sinceRef))
            args.Add($"{sinceRef}..HEAD");
        else if (!string.IsNullOrWhiteSpace(untilRef))
            args.Add(untilRef);

        var (exit, stdout, stderr) = await RunGitAsync(repositoryPath, args, cancellationToken)
            .ConfigureAwait(false);

        if (exit != 0)
            throw new InvalidOperationException($"git log 失败 (exit {exit}): {stderr}");

        return ParseLog(stdout);
    }

    public async Task<IReadOnlyList<GitTagInfo>> ListTagsAsync(
        string repositoryPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryPath);

        if (!await IsGitRepositoryAsync(repositoryPath, cancellationToken).ConfigureAwait(false))
            throw new InvalidOperationException($"路径不是有效的 Git 仓库：{repositoryPath}");

        // 按 creatordate 倒序；轻量/附注标签都支持
        var args = new[]
        {
            "for-each-ref",
            "--sort=-creatordate",
            "--format=%(refname:short)%x1f%(objectname)%x1f%(objectname:short)%x1f%(creatordate:iso-strict)%x1f%(subject)",
            "refs/tags"
        };

        var (exit, stdout, stderr) = await RunGitAsync(repositoryPath, args, cancellationToken)
            .ConfigureAwait(false);

        if (exit != 0)
            throw new InvalidOperationException($"git for-each-ref 失败 (exit {exit}): {stderr}");

        var list = new List<GitTagInfo>();
        if (string.IsNullOrWhiteSpace(stdout))
            return list;

        foreach (var line in stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split('\x1f');
            if (parts.Length < 3)
                continue;

            DateTimeOffset? taggedAt = null;
            if (parts.Length > 3 && DateTimeOffset.TryParse(parts[3].Trim(), out var dt))
                taggedAt = dt;

            list.Add(new GitTagInfo
            {
                Name = parts[0].Trim(),
                CommitHash = parts[1].Trim(),
                ShortHash = parts[2].Trim(),
                TaggedAt = taggedAt,
                Message = parts.Length > 4 ? parts[4].Trim() : string.Empty
            });
        }

        return list;
    }

    public async Task<IReadOnlyList<GitCommitInfo>> GetCommitsAsync(
        ReleaseNotesRequest request,
        IProgress<GenerationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(request.RepositoryPath);

        if (!await IsGitRepositoryAsync(request.RepositoryPath, cancellationToken).ConfigureAwait(false))
            throw new InvalidOperationException($"路径不是有效的 Git 仓库：{request.RepositoryPath}");

        progress?.Report(new GenerationProgress
        {
            Phase = "Git",
            Message = "正在解析提交范围…",
            Current = 0,
            Total = 1
        });

        var rangeArg = await ResolveRevisionRangeAsync(
            request.RepositoryPath,
            request.SinceRef,
            request.UntilRef,
            progress,
            cancellationToken).ConfigureAwait(false);

        progress?.Report(new GenerationProgress
        {
            Phase = "Git",
            Message = rangeArg is null
                ? "正在读取最近 commit 历史…"
                : $"正在读取范围：{ShortenRange(rangeArg)}",
            Current = 0,
            Total = 1
        });

        var args = new List<string>
        {
            "log",
            "--date=iso-strict",
            "--pretty=format:%H%x1f%h%x1f%an%x1f%ae%x1f%aI%x1f%s%x1f%b%x1e"
        };

        if (request.ExcludeMerges)
            args.Add("--no-merges");

        args.Add($"-n{Math.Clamp(request.MaxCommits, 1, 500)}");

        if (rangeArg is not null)
            args.Add(rangeArg);

        var (exit, stdout, stderr) = await RunGitAsync(request.RepositoryPath, args, cancellationToken)
            .ConfigureAwait(false);

        if (exit != 0)
            throw new InvalidOperationException($"git log 失败 (exit {exit}): {stderr}");

        var commits = ParseLog(stdout);

        // 若开启排除 merge 后为空，再试一次包含 merge，避免误报
        if (commits.Count == 0 && request.ExcludeMerges && rangeArg is not null)
        {
            var retryArgs = new List<string>
            {
                "log",
                "--date=iso-strict",
                "--pretty=format:%H%x1f%h%x1f%an%x1f%ae%x1f%aI%x1f%s%x1f%b%x1e",
                $"-n{Math.Clamp(request.MaxCommits, 1, 500)}",
                rangeArg
            };
            var (exit2, stdout2, _) = await RunGitAsync(request.RepositoryPath, retryArgs, cancellationToken)
                .ConfigureAwait(false);
            if (exit2 == 0)
            {
                var withMerges = ParseLog(stdout2);
                if (withMerges.Count > 0)
                {
                    progress?.Report(new GenerationProgress
                    {
                        Phase = "Git",
                        Message = "范围内仅有 Merge Commit，已自动包含它们。",
                        Current = 0,
                        Total = 1
                    });
                    commits = withMerges;
                }
            }
        }

        if (commits.Count == 0)
        {
            // 指定了范围仍为空 → 抛出可读错误；未指定范围则返回空列表
            if (rangeArg is not null
                || !string.IsNullOrWhiteSpace(request.SinceRef)
                || !string.IsNullOrWhiteSpace(request.UntilRef))
            {
                throw new InvalidOperationException(
                    BuildEmptyRangeMessage(request.SinceRef, request.UntilRef, rangeArg));
            }

            return Array.Empty<GitCommitInfo>();
        }

        var result = new List<GitCommitInfo>(commits.Count);

        for (var i = 0; i < commits.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            progress?.Report(new GenerationProgress
            {
                Phase = "Git",
                Message = $"正在获取 diff：{commits[i].ShortHash} {commits[i].Subject}",
                Current = i + 1,
                Total = commits.Count
            });

            var rawDiff = await GetDiffAsync(request.RepositoryPath, commits[i].Hash, cancellationToken)
                .ConfigureAwait(false);

            var (diffText, wasTruncated) = _diffTruncator.Truncate(rawDiff, request.MaxDiffChars);
            commits[i].Diff = diffText;
            commits[i].DiffTruncated = wasTruncated;
            result.Add(commits[i]);
        }

        return result;
    }

    /// <summary>
    /// 将 Since/Until 规范为 git log 可用的 revision 参数。
    /// 语义：<c>A..B</c> = 从 B 可达、从 A 不可达的提交（不含 A，含 B 路径上的提交）。
    /// 若用户把新/旧选反，自动交换。
    /// </summary>
    private async Task<string?> ResolveRevisionRangeAsync(
        string repoPath,
        string? sinceRef,
        string? untilRef,
        IProgress<GenerationProgress>? progress,
        CancellationToken cancellationToken)
    {
        var since = string.IsNullOrWhiteSpace(sinceRef) ? null : sinceRef.Trim();
        var until = string.IsNullOrWhiteSpace(untilRef) ? null : untilRef.Trim();

        if (since is null && until is null)
            return null;

        // 仅 Until：列出该提交及其祖先（受 -n 限制）
        if (since is null)
            return until;

        // 仅 Since：Since..HEAD
        until ??= "HEAD";

        if (string.Equals(since, until, StringComparison.OrdinalIgnoreCase) ||
            await AreSameCommitAsync(repoPath, since, until, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException(
                "Since 与 Until 指向同一提交，范围为空。请让 Until 比 Since 更新（列表更上方）。");
        }

        // 正向：since..until
        var forward = $"{since}..{until}";
        var forwardCount = await CountCommitsInRangeAsync(repoPath, forward, cancellationToken)
            .ConfigureAwait(false);
        if (forwardCount > 0)
            return forward;

        // 反向：用户很可能把新/旧选反了（列表从上到下选时很常见）
        var reverse = $"{until}..{since}";
        var reverseCount = await CountCommitsInRangeAsync(repoPath, reverse, cancellationToken)
            .ConfigureAwait(false);
        if (reverseCount > 0)
        {
            progress?.Report(new GenerationProgress
            {
                Phase = "Git",
                Message = $"检测到 Since/Until 时间顺序颠倒，已自动纠正为 {ShortenHash(until)}..{ShortenHash(since)}（共 {reverseCount} 条）",
                Current = 0,
                Total = 1
            });
            return reverse;
        }

        // 仍为空：可能 Since 已是 Until/HEAD 的 tip
        return forward;
    }

    private async Task<bool> AreSameCommitAsync(
        string repoPath, string a, string b, CancellationToken ct)
    {
        var (exitA, outA, _) = await RunGitAsync(repoPath, ["rev-parse", a], ct).ConfigureAwait(false);
        var (exitB, outB, _) = await RunGitAsync(repoPath, ["rev-parse", b], ct).ConfigureAwait(false);
        if (exitA != 0 || exitB != 0)
            return false;
        return string.Equals(outA.Trim(), outB.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private async Task<int> CountCommitsInRangeAsync(
        string repoPath, string range, CancellationToken ct)
    {
        var (exit, stdout, _) = await RunGitAsync(repoPath, ["rev-list", "--count", range], ct)
            .ConfigureAwait(false);
        if (exit != 0)
            return 0;
        return int.TryParse(stdout.Trim(), out var n) ? n : 0;
    }

    private static string ShortenHash(string refOrHash)
    {
        if (refOrHash.Length >= 40 && refOrHash.All(Uri.IsHexDigit))
            return refOrHash[..7];
        return refOrHash.Length > 12 ? refOrHash[..12] + "…" : refOrHash;
    }

    private static string ShortenRange(string range)
    {
        var parts = range.Split("..", 2, StringSplitOptions.None);
        return parts.Length == 2
            ? $"{ShortenHash(parts[0])}..{ShortenHash(parts[1])}"
            : ShortenHash(range);
    }

    private static string BuildEmptyRangeMessage(string? since, string? until, string? resolvedRange)
    {
        var sb = new StringBuilder();
        sb.AppendLine("所选范围内没有找到任何 commit。");
        sb.AppendLine();
        sb.AppendLine("说明：Git 范围 A..B 表示「从 B 可达、但不经过 A」的提交（不含 A）。");
        sb.AppendLine("  · Since = 较旧的起点（不含）");
        sb.AppendLine("  · Until = 较新的终点（含路径上的提交）");
        sb.AppendLine("  · 列表默认新→旧，请把更靠下（更旧）的提交选为 Since，更靠上（更新）的选为 Until。");
        sb.AppendLine();
        sb.Append("当前选择：Since=");
        sb.Append(string.IsNullOrWhiteSpace(since) ? "(不限制)" : ShortenHash(since));
        sb.Append("，Until=");
        sb.Append(string.IsNullOrWhiteSpace(until) ? "HEAD" : ShortenHash(until));
        if (!string.IsNullOrWhiteSpace(resolvedRange))
        {
            sb.Append("，解析范围=");
            sb.Append(ShortenRange(resolvedRange));
        }
        sb.AppendLine("。");
        sb.AppendLine();
        sb.AppendLine("常见原因：");
        sb.AppendLine("  1) Since 已经是最新提交，Since..HEAD 为空；");
        sb.AppendLine("  2) Since 与 Until 相同；");
        sb.AppendLine("  3) 两个提交不在同一祖先链上。");
        return sb.ToString().TrimEnd();
    }

    private async Task<string> GetDiffAsync(string repoPath, string hash, CancellationToken ct)
    {
        var (exit, stdout, stderr) = await RunGitAsync(
            repoPath,
            ["show", "--format=", "--unified=3", "--find-renames", hash],
            ct).ConfigureAwait(false);

        if (exit != 0)
            return $"(failed to get diff: {stderr.Trim()})";

        return stdout;
    }

    private static List<GitCommitInfo> ParseLog(string stdout)
    {
        var list = new List<GitCommitInfo>();
        if (string.IsNullOrWhiteSpace(stdout))
            return list;

        var records = stdout.Split('\x1e', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var record in records)
        {
            var parts = record.Split('\x1f');
            if (parts.Length < 6)
                continue;

            var hash = parts[0].Trim();
            var shortHash = parts[1].Trim();
            var author = parts[2].Trim();
            var email = parts[3].Trim();
            var dateRaw = parts[4].Trim();
            var subject = parts[5].Trim();
            var body = parts.Length > 6 ? string.Join("\x1f", parts.Skip(6)).Trim() : string.Empty;

            if (!DateTimeOffset.TryParse(dateRaw, out var authoredAt))
                authoredAt = DateTimeOffset.Now;

            list.Add(new GitCommitInfo
            {
                Hash = hash,
                ShortHash = shortHash,
                AuthorName = author,
                AuthorEmail = email,
                AuthoredAt = authoredAt,
                Subject = subject,
                Body = body
            });
        }

        return list;
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunGitAsync(
        string workingDirectory,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "git",
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var arg in arguments)
            psi.ArgumentList.Add(arg);

        using var process = new Process { StartInfo = psi };
        if (!process.Start())
            throw new InvalidOperationException("无法启动 git 进程。请确认本机已安装 Git 并加入 PATH。");

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);

        return (process.ExitCode, stdout, stderr);
    }
}
