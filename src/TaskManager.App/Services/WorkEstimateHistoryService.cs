using TaskManager.Data;
using TaskManager.Domain;

namespace TaskManager.Services;

/// <summary>作業時間見積の比較に使う完了タスクの実績を集計する。</summary>
public sealed class WorkEstimateHistoryService(TimeEntryRepository timeEntryRepository, TimeProvider timeProvider)
{
    // 実績の取得元と現在時刻の供給元を保持する。
    private readonly TimeEntryRepository timeEntries = timeEntryRepository;
    private readonly TimeProvider clock = timeProvider;

    public async Task<WorkEstimateExample[]> GetExamplesAsync(
        string category,
        string? projectIdentifier,
        string? search,
        int maximumExamples,
        CancellationToken cancellationToken = default)
    {
        // 絞込条件に合う確認済み実績と作業内容を新しい順に返す。
        if (category is not (TaskConstants.WorkCategory or TaskConstants.PrivateCategory) || maximumExamples is < 1 or > 20)
        {
            throw new ArgumentException("区分は仕事または私用、取得件数は1～20を指定してください。");
        }

        string keyword = search?.Trim() ?? string.Empty;
        string? project = string.IsNullOrWhiteSpace(projectIdentifier) ? null : projectIdentifier.Trim();
        DateTimeOffset currentTime = clock.GetUtcNow();
        List<CompletedTaskWorkEntry> entries = await timeEntries.GetCompletedTaskWorkAsync(category, project, cancellationToken);
        List<WorkEstimateExample> examples = [];
        foreach (IGrouping<string, CompletedTaskWorkEntry> group in entries.GroupBy(entry => entry.TaskIdentifier))
        {
            cancellationToken.ThrowIfCancellationRequested();
            CompletedTaskWorkEntry task = group.First();
            if (keyword.Length > 0 && !task.Title.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                && !task.Details.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                && !task.CompletionCondition.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (group.Any(entry => entry.NeedsReview || entry.EndAt is not { } end || end < entry.StartAt || end > currentTime))
            {
                continue;
            }

            // タスク単位で1分以上の実績を採用し、分未満の端数を四捨五入する。
            double actualMinutes = CalculateWorkedMinutes(group);
            if (actualMinutes >= 1)
            {
                int roundedMinutes = (int)Math.Min(Math.Round(actualMinutes, MidpointRounding.AwayFromZero), int.MaxValue);
                examples.Add(new WorkEstimateExample(task.TaskIdentifier, task.ProjectIdentifier, task.Title, task.Details,
                    task.CompletionCondition, task.EstimatedMinutes, roundedMinutes, group.Max(entry => entry.EndAt!.Value)));
            }
        }

        return examples.OrderByDescending(example => example.LastWorkedAt).Take(maximumExamples).ToArray();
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
}

// Codexが作業内容と実績を比較するための1件分の情報を保持する。
public sealed record WorkEstimateExample(string TaskIdentifier, string? ProjectIdentifier, string Title,
    string Details, string CompletionCondition, int EstimatedMinutes, int ActualMinutes, DateTimeOffset LastWorkedAt);
