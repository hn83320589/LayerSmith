using LayerSmith.Core;
using LayerSmith.Core.Jobs;

namespace LayerSmith.Presenters;

/// <summary>把背景執行緒回報的進度切回畫面執行緒。</summary>
internal sealed class DispatchedProgress(IUiDispatcher dispatcher, Action<JobProgress> show) : IProgress<JobProgress>
{
    public void Report(JobProgress value) => dispatcher.Post(() => show(value));
}

internal static class ErrorText
{
    /// <summary>可預期、應以訊息告知使用者的錯誤；其餘視為程式錯誤，照常往外拋。</summary>
    public static bool IsExpected(Exception error) => error is UserInputException or IOException or UnauthorizedAccessException;

    public static string Describe(Exception error) => error switch
    {
        UserInputException => error.Message,
        FileNotFoundException or DirectoryNotFoundException => "找不到檔案，可能已被移動或刪除。",
        UnauthorizedAccessException => "沒有權限存取這個位置，請換一個資料夾。",
        _ => $"檔案存取失敗：{error.Message}",
    };
}
