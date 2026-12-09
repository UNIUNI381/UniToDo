using System.Text;
using System.Text.RegularExpressions;
using TaskManager.Data;
using TaskManager.Domain;

namespace TaskManager.Services;

/// <summary>完了タスクの実績で入力された作業時間を補正する。</summary>
public sealed class WorkEstimateService(TimeEntryRepository timeEntryRepository, TimeProvider timeProvider)
{
    // 実績の取得元と現在時刻の供給元を保持する。
    private readonly TimeEntryRepository timeEntries = timeEntryRepository;
    private readonly TimeProvider clock = timeProvider;

    // 採用する比較対象の上限と、名称一致度の下限を保持する。
    private const int MaximumSamples = 8;
    private const double StrongTitleSimilarity = 0.50;
    private const double ComparableTitleSimilarity = 0.18;

    /// <summary>名称と作業規模が近い実績から補正した総作業分数を返す。</summary>
    public async Task<WorkEstimateResult> EstimateAsync(
        string title,
        string category,
        string? projectIdentifier,
        int estimatedMinutes,
        string? taskIdentifier = null,
        CancellationToken cancellationToken = default)
    {
        // 通常のタスク入力と同じ区分と名称長を検証する。
        if (string.IsNullOrWhiteSpace(title) || title.Length > 200 || estimatedMinutes < 1
            || category is not (TaskConstants.WorkCategory or TaskConstants.PrivateCategory))
        {
            throw new ArgumentException("名称（200文字以内）、仕事または私用の区分、1分以上の見積時間を指定してください。");
        }

        // 1タスクを1件とし、名称の一致度、プロジェクト、実績の新しさで比較対象を並べる。
        string normalizedTitle = NormalizeTitle(title);
        HashSet<string> titlePairs = GetCharacterPairs(normalizedTitle);
        string? project = string.IsNullOrWhiteSpace(projectIdentifier) ? null : projectIdentifier.Trim();
        DateTimeOffset currentTime = clock.GetUtcNow();
        List<CompletedTaskWorkEntry> entries = await timeEntries.GetCompletedTaskWorkAsync(
            category, taskIdentifier?.Trim(), cancellationToken);
        List<WorkSample> samples = [];
        foreach (IGrouping<string, CompletedTaskWorkEntry> group in entries.GroupBy(entry => entry.TaskIdentifier))
        {
            cancellationToken.ThrowIfCancellationRequested();
            CompletedTaskWorkEntry task = group.First();
            string pastTitle = NormalizeTitle(task.Title);
            double similarity = CalculateTitleSimilarity(normalizedTitle, titlePairs, pastTitle);
            if (similarity < ComparableTitleSimilarity || group.Any(entry =>
                entry.NeedsReview || entry.EndAt is not { } end || end < entry.StartAt || end > currentTime))
            {
                continue;
            }

            double actualMinutes = CalculateWorkedMinutes(group);
            if (actualMinutes >= 1)
            {
                samples.Add(new WorkSample(actualMinutes, task.EstimatedMinutes, similarity,
                    string.Equals(task.ProjectIdentifier, project, StringComparison.OrdinalIgnoreCase),
                    group.Max(entry => entry.EndAt!.Value)));
            }
        }

        WorkSample[] ranked = samples.OrderByDescending(sample => sample.Similarity)
            .ThenByDescending(sample => sample.SameProject)
            .ThenByDescending(sample => sample.LastWorkedAt)
            .ToArray();
        WorkSample[] selected = ranked.Where(sample => sample.Similarity >= StrongTitleSimilarity)
            .Take(MaximumSamples).ToArray();
        string basis = "similarTitle";
        if (selected.Length == 0)
        {
            // 名称だけで選びにくい場合は見積が半分から2倍の作業を3件以上必要とする。
            selected = ranked.Where(sample => sample.EstimatedMinutes >= estimatedMinutes / 2.0
                && sample.EstimatedMinutes <= estimatedMinutes * 2.0)
                .Take(MaximumSamples).ToArray();
            if (selected.Length < 3)
            {
                return new WorkEstimateResult(null, selected.Length, null, null);
            }
            basis = "similarScope";
        }

        // 外れ値に強い中央値を使い、件数に応じて入力見積へ最大半分まで反映する。
        double[] durations = selected.Select(sample => sample.ActualMinutes).Order().ToArray();
        double median = (durations[(durations.Length - 1) / 2] + durations[durations.Length / 2]) / 2;
        double weight = Math.Min(0.5, selected.Length / (selected.Length + 3.0));
        double suggestion = estimatedMinutes + (median - estimatedMinutes) * weight;
        return new WorkEstimateResult(RoundMinutes(suggestion), selected.Length, RoundMinutes(median), basis);
    }

    private static string NormalizeTitle(string title)
    {
        // 全半角・大文字小文字を揃え、空白や記号の表記差を取り除く。
        return Regex.Replace(title.Normalize(NormalizationForm.FormKC).ToUpperInvariant(), @"[\s\p{P}\p{S}]+", "");
    }

    private static HashSet<string> GetCharacterPairs(string title)
    {
        // 日付や連番の違いを吸収し、日本語も分かち書きせず隣り合う文字で比較する。
        Rune[] characters = Regex.Replace(title, @"\d+", "#").EnumerateRunes().ToArray();
        HashSet<string> pairs = new(StringComparer.Ordinal);
        for (int index = 1; index < characters.Length; index++)
        {
            pairs.Add(characters[index - 1].ToString() + characters[index].ToString());
        }
        return pairs;
    }

    private static double CalculateTitleSimilarity(string title, HashSet<string> titlePairs, string pastTitle)
    {
        // 共通する文字ペアの割合をDice係数で0～1に揃える。
        if (title.Length > 0 && title == pastTitle)
        {
            return 1;
        }
        if (titlePairs.Count == 0)
        {
            return 0;
        }
        HashSet<string> pastPairs = GetCharacterPairs(pastTitle);
        return 2.0 * pastPairs.Count(titlePairs.Contains) / (titlePairs.Count + pastPairs.Count);
    }

    private static double CalculateWorkedMinutes(IEnumerable<CompletedTaskWorkEntry> entries)
    {
        // 分割ログを足し、同じタスク内で重なった時間は1回だけ数える。
        DateTimeOffset coveredUntil = DateTimeOffset.MinValue;
        double totalMinutes = 0;
        foreach (CompletedTaskWorkEntry entry in entries.OrderBy(entry => entry.StartAt))
        {
            DateTimeOffset end = entry.EndAt!.Value;
            DateTimeOffset uncoveredStart = entry.StartAt > coveredUntil ? entry.StartAt : coveredUntil;
            if (end > uncoveredStart)
            {
                totalMinutes += (end - uncoveredStart).TotalMinutes;
                coveredUntil = end;
            }
        }
        return totalMinutes;
    }

    private static int RoundMinutes(double minutes)
    {
        // 端数は四捨五入し、入力欄に収まる正の整数分にする。
        return (int)Math.Clamp(Math.Round(minutes, MidpointRounding.AwayFromZero), 1, int.MaxValue);
    }

    // 候補タスクの実績、元の見積、名称と所属の一致度、実施時刻を保持する。
    private sealed record WorkSample(
        double ActualMinutes, int EstimatedMinutes, double Similarity, bool SameProject, DateTimeOffset LastWorkedAt);
}

// 提案分数、採用対象数、実績中央値、選定理由を画面へ返す。
public sealed record WorkEstimateResult(int? SuggestedMinutes, int SampleCount, int? MedianActualMinutes, string? Basis);
