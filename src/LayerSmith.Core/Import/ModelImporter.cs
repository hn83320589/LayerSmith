using LayerSmith.Core.Geometry;

namespace LayerSmith.Core.Import;

public enum LengthUnit
{
    Millimeter,
    Inch,
}

/// <summary>依副檔名選擇讀取器，並換算為公釐。</summary>
public static class ModelImporter
{
    public const double MillimetersPerInch = 25.4;

    /// <summary>座標上限 100 公尺。遠大於任何列印範圍，並確保後續整數座標運算不會溢位。</summary>
    public const double MaxCoordinateMm = 100_000;

    public static bool IsSupported(string path) => Path.GetExtension(path).ToLowerInvariant() is ".stl" or ".obj";

    public static Mesh Load(string path, LengthUnit unit = LengthUnit.Millimeter)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        if (!IsSupported(path))
        {
            throw new ModelFormatException($"不支援的檔案格式「{extension}」，請使用 STL 或 OBJ。");
        }

        byte[] data = File.ReadAllBytes(path);
        return extension == ".stl" ? StlReader.Read(data, unit) : ObjReader.Read(data, unit);
    }

    internal static double ScaleOf(LengthUnit unit) => unit switch
    {
        LengthUnit.Millimeter => 1,
        LengthUnit.Inch => MillimetersPerInch,
        _ => throw new ArgumentOutOfRangeException(nameof(unit), unit, "未知的單位"),
    };
}
