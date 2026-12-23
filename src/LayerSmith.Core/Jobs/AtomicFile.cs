namespace LayerSmith.Core.Jobs;

/// <summary>先寫暫存檔，完成後一次更名取代；失敗或取消時不留下任何檔案，也不動到舊檔。</summary>
public static class AtomicFile
{
    public static void Write(string path, Action<Stream> write, CancellationToken cancellation = default)
    {
        string fullPath = Path.GetFullPath(path);
        string folder = Path.GetDirectoryName(fullPath) ?? throw new ArgumentException("路徑不可為磁碟根目錄。", nameof(path));
        string temporary = Path.Combine(folder, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16))
            {
                write(stream);
                stream.Flush(flushToDisk: true);
            }

            cancellation.ThrowIfCancellationRequested(); // 最後一個可取消的時間點，更名後即視為完成。
            File.Move(temporary, fullPath, overwrite: true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }
}
