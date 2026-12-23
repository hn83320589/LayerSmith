using System.Text.Encodings.Web;
using System.Text.Json;
using LayerSmith.Core.Jobs;

namespace LayerSmith.Core.Settings;

/// <summary>所有設定檔內容。</summary>
public sealed record ProfileLibrary
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;
    public IReadOnlyList<PrinterProfile> Printers { get; init; } = [new PrinterProfile()];
    public IReadOnlyList<MaterialProfile> Materials { get; init; } =
    [
        new MaterialProfile(),
        new MaterialProfile { Name = "PETG", Density = 1.27, NozzleTemperature = 235, BedTemperature = 80, FanSpeed = 0.4 },
        new MaterialProfile { Name = "ABS", Density = 1.04, NozzleTemperature = 245, BedTemperature = 100, FanSpeed = 0 },
    ];

    public PrintSettings Settings { get; init; } = new();
    public string? SelectedPrinter { get; init; }
    public string? SelectedMaterial { get; init; }

    public PrinterProfile CurrentPrinter => Printers.FirstOrDefault(p => p.Name == SelectedPrinter) ?? Printers[0];
    public MaterialProfile CurrentMaterial => Materials.FirstOrDefault(m => m.Name == SelectedMaterial) ?? Materials[0];

    public IReadOnlyList<string> Validate()
    {
        if (Version != CurrentVersion)
        {
            return [$"不支援的設定檔版本 {Version}。"];
        }

        if (Printers is null || Materials is null || Settings is null || Printers.Contains(null!) || Materials.Contains(null!))
        {
            return ["設定檔缺少必要的區段。"];
        }

        var errors = new List<string>();
        CheckNames(Printers.Select(p => p.Name), "印表機");
        CheckNames(Materials.Select(m => m.Name), "材料");
        errors.AddRange(Printers.SelectMany(p => p.Validate().Select(e => $"印表機「{p.Name}」：{e}")));
        errors.AddRange(Materials.SelectMany(m => m.Validate().Select(e => $"材料「{m.Name}」：{e}")));
        errors.AddRange(Settings.Validate());
        return errors;

        void CheckNames(IEnumerable<string> names, string kind)
        {
            string[] all = [.. names];
            if (all.Length == 0)
            {
                errors.Add($"至少需要一個{kind}設定檔。");
            }

            foreach (var group in all.GroupBy(n => n).Where(g => g.Count() > 1))
            {
                errors.Add($"{kind}設定檔名稱重複：「{group.Key}」。");
            }
        }
    }
}

/// <summary>讀取結果；Warning 不為 null 時代表原檔無法使用，已改用預設值。</summary>
public sealed record ProfileLoadResult(ProfileLibrary Library, string? Warning);

public interface IProfileStore
{
    ProfileLoadResult Load();

    void Save(ProfileLibrary library);
}

/// <summary>把設定檔存成單一 JSON 檔。</summary>
public sealed class ProfileStore(string folder) : IProfileStore
{
    private const string FileName = "profiles.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        IgnoreReadOnlyProperties = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // 只存本機檔案，保留中文以便閱讀。
    };

    public string FilePath { get; } = Path.Combine(folder, FileName);

    public static ProfileStore CreateDefault() =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LayerSmith"));

    public ProfileLoadResult Load()
    {
        if (!File.Exists(FilePath))
        {
            return new ProfileLoadResult(new ProfileLibrary(), null);
        }

        string reason;
        try
        {
            var library = JsonSerializer.Deserialize<ProfileLibrary>(File.ReadAllText(FilePath), Options);
            var errors = library?.Validate() ?? ["檔案內容是空的。"];
            if (errors.Count == 0)
            {
                return new ProfileLoadResult(library!, null);
            }

            reason = string.Join(" ", errors);
        }
        catch (JsonException ex)
        {
            reason = $"格式錯誤（第 {ex.LineNumber + 1} 行）。";
        }

        return new ProfileLoadResult(new ProfileLibrary(), $"設定檔無法使用，已改用預設值。原因：{reason} 原檔已備份為 {Backup()}。");
    }

    public void Save(ProfileLibrary library)
    {
        var errors = library.Validate();
        if (errors.Count > 0)
        {
            throw new ArgumentException(string.Join("\n", errors), nameof(library));
        }

        Directory.CreateDirectory(folder);
        AtomicFile.Write(FilePath, stream => JsonSerializer.Serialize(stream, library, Options));
    }

    /// <summary>保留損毀的檔案，避免之後儲存時覆蓋掉還能救回的內容。</summary>
    private string Backup()
    {
        for (int i = 1; ; i++)
        {
            string name = $"profiles.invalid-{i}.json";
            string target = Path.Combine(folder, name);
            if (!File.Exists(target))
            {
                File.Copy(FilePath, target);
                return name;
            }
        }
    }
}
