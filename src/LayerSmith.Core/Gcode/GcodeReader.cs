using System.Globalization;
using LayerSmith.Core.Planning;
using LayerSmith.Core.Timing;
using LayerSmith.Core.Toolpaths;

namespace LayerSmith.Core.Gcode;

/// <summary>
/// 讀回的 G-code。FilamentMm 不含起始與結束區段；CustomFilamentMm 為這兩段的用量。
/// </summary>
public sealed record GcodeFile(PrintPlan Plan, double FilamentMm, double CustomFilamentMm, double Seconds, IReadOnlyList<string> Warnings);

/// <summary>
/// G-code 讀取器。本程式輸出的檔案可完整還原；其他切片軟體的檔案盡力讀取，
/// 支援 G90/G91、M82/M83 與 G92，不支援弧線。
/// </summary>
public sealed class GcodeReader
{
    private const double DefaultAcceleration = 1000;

    private readonly List<PlannedLayer> _layers = [];
    private readonly List<string> _warnings = [];
    private readonly List<GridPoint> _points = [];
    private List<PlannedPath> _paths = [];

    private double _x, _y, _z, _e;
    private bool _relativePosition, _relativeExtrusion;
    private int _feed = 1500, _travelFeed, _zFeed, _retractFeed;
    private double _retractMm;

    private PathKind _kind = PathKind.Unclassified;
    private int _layerIndex = -1, _layerZ;
    private bool _hasLayerMarkers, _inCustomSection;
    private double _pathFilament, _filament, _customFilament;
    private int _pathFeed;
    private bool _pathRetracted, _retractPending;
    private TimeEstimator _time = new(DefaultAcceleration);
    private double _acceleration = DefaultAcceleration;

    private GcodeReader()
    {
    }

    public static GcodeFile Read(TextReader input, CancellationToken cancellation = default)
    {
        var reader = new GcodeReader();
        int number = 0;
        while (input.ReadLine() is { } line)
        {
            number++;
            if (number % 4096 == 0)
            {
                cancellation.ThrowIfCancellationRequested();
            }

            reader.ProcessLine(line, number);
        }

        return reader.Finish();
    }

    private GcodeFile Finish()
    {
        FinishLayer();
        if (_layers.Count == 0)
        {
            throw new GcodeFormatException("檔案中沒有任何列印路徑。");
        }

        if (_layers.Any(l => l.Paths.Any(p => p.Kind == PathKind.Unclassified)))
        {
            _warnings.Add("部分路徑沒有標示種類，以「未分類」顯示。");
        }

        var motion = new MotionSettings(_travelFeed, _zFeed, _retractFeed, _retractMm, _acceleration);
        return new GcodeFile(new PrintPlan(_layers, motion), _filament, _customFilament, _time.Flush(), _warnings);
    }

    private void ProcessLine(string line, int number)
    {
        if (line.StartsWith(';'))
        {
            ProcessComment(line);
            return;
        }

        int comment = line.IndexOf(';');
        var code = (comment < 0 ? line : line.AsSpan(0, comment)).Trim();
        if (code.IsEmpty)
        {
            return;
        }

        var words = new Words(code, number);
        switch (words.Command)
        {
            case "G0" or "G1" or "G00" or "G01":
                Move(words);
                break;
            case "G2" or "G3" or "G02" or "G03":
                throw new GcodeFormatException($"第 {number} 行使用弧線指令 {words.Command}，本程式不支援。");
            case "G20":
                throw new GcodeFormatException($"第 {number} 行切換為英吋單位，本程式不支援。");
            case "G28":
                Home(words);
                break;
            case "G90":
                _relativePosition = _relativeExtrusion = false;
                break;
            case "G91":
                _relativePosition = _relativeExtrusion = true;
                break;
            case "M82":
                _relativeExtrusion = false;
                break;
            case "M83":
                _relativeExtrusion = true;
                break;
            case "G92":
                _x = words.X ?? _x;
                _y = words.Y ?? _y;
                _z = words.Z ?? _z;
                _e = words.E ?? _e;
                break;
        }
    }

    private void Home(Words words)
    {
        bool all = words.X is null && words.Y is null && words.Z is null;
        _x = all || words.X is not null ? 0 : _x;
        _y = all || words.Y is not null ? 0 : _y;
        _z = all || words.Z is not null ? 0 : _z;
    }

    private void ProcessComment(string line)
    {
        if (line.StartsWith(GcodeMarkers.Layer, StringComparison.Ordinal))
        {
            FinishLayer();
            _hasLayerMarkers = true;
            _layerIndex = int.TryParse(line.AsSpan(GcodeMarkers.Layer.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out int index)
                ? index
                : _layerIndex + 1;
            _layerZ = Grid(_z);
        }
        else if (line.StartsWith(GcodeMarkers.Type, StringComparison.Ordinal))
        {
            FinishPath();
            _kind = GcodeMarkers.KindOf(line.AsSpan(GcodeMarkers.Type.Length));
        }
        else if (line.StartsWith(GcodeMarkers.Acceleration, StringComparison.Ordinal)
            && double.TryParse(line.AsSpan(GcodeMarkers.Acceleration.Length), NumberStyles.Float, CultureInfo.InvariantCulture, out double acceleration)
            && acceleration > 0)
        {
            _acceleration = acceleration;
            _time = new TimeEstimator(acceleration);
        }
        else if (line is GcodeMarkers.StartBegin or GcodeMarkers.EndBegin)
        {
            FinishPath();
            _inCustomSection = true;
        }
        else if (line is GcodeMarkers.StartEnd or GcodeMarkers.EndEnd)
        {
            _inCustomSection = false;
        }
    }

    private void Move(Words words)
    {
        double x = Target(_x, words.X), y = Target(_y, words.Y), z = Target(_z, words.Z);
        double extrusion = words.E is not { } e ? 0 : _relativeExtrusion ? e : e - _e;
        _e += extrusion;
        _feed = words.F is { } f ? Math.Max(1, (int)Math.Round(f)) : _feed;
        bool movesPlane = words.X is not null || words.Y is not null;
        bool movesZ = z != _z;
        var from = new GridPoint(Grid(_x), Grid(_y));
        (_x, _y, _z) = (x, y, z);
        if (_inCustomSection)
        {
            _customFilament += extrusion;
            return;
        }

        var target = new GridPoint(Grid(x), Grid(y));
        long units = (long)Math.Round(extrusion * MotionSequence.ExtrusionUnitsPerMm);
        if (movesZ)
        {
            FinishPath();
            _zFeed = _feed;
            _time.Add(new Motion(MotionType.LiftZ, target, Grid(z), 0, _feed));
        }

        if (movesPlane && words.E is not null && extrusion >= 0)
        {
            Extrude(from, target, extrusion, units);
        }
        else if (movesPlane)
        {
            FinishPath();
            _travelFeed = _feed;
            _time.Add(new Motion(MotionType.Travel, target, Grid(z), 0, _feed));
        }
        else if (extrusion != 0)
        {
            FinishPath();
            _retractFeed = _feed;
            if (extrusion < 0)
            {
                _retractPending = true;
                _retractMm = -extrusion;
            }

            _filament += extrusion;
            _time.Add(new Motion(extrusion < 0 ? MotionType.Retract : MotionType.Prime, target, Grid(z), units, _feed));
        }
    }

    private void Extrude(GridPoint from, GridPoint target, double extrusion, long units)
    {
        if (_points.Count == 0)
        {
            StartLayerIfNeeded();
            _points.Add(from);
            _pathFeed = _feed;
            _pathRetracted = _retractPending;
            _retractPending = false;
        }

        _points.Add(target);
        _pathFilament += extrusion;
        _filament += extrusion;
        _time.Add(new Motion(MotionType.Extrude, target, _layerZ, units, _feed));
    }

    /// <summary>沒有層標記的檔案，以擠出時的 Z 高度分層。</summary>
    private void StartLayerIfNeeded()
    {
        int z = Grid(_z);
        if (!_hasLayerMarkers && (_layerIndex < 0 || z != _layerZ))
        {
            FinishLayer();
            _layerIndex++;
        }

        _layerZ = z;
    }

    private void FinishPath()
    {
        if (_points.Count > 1)
        {
            _paths.Add(new PlannedPath(_kind, [.. _points], _pathFeed, _pathRetracted, _pathFilament));
        }

        _points.Clear();
        _pathFilament = 0;
    }

    private void FinishLayer()
    {
        FinishPath();
        if (_paths.Count > 0)
        {
            _layers.Add(new PlannedLayer(_layerIndex, _layerZ, _paths));
        }

        _paths = [];
    }

    private double Target(double current, double? word) => word is not { } value ? current : _relativePosition ? current + value : value;

    private static int Grid(double mm) => (int)Math.Clamp(Math.Round(mm * GridPoint.UnitsPerMm), int.MinValue, int.MaxValue);

    /// <summary>一行指令拆解後的字母與數值。</summary>
    private readonly ref struct Words
    {
        public string Command { get; }
        public double? X { get; }
        public double? Y { get; }
        public double? Z { get; }
        public double? E { get; }
        public double? F { get; }

        public Words(ReadOnlySpan<char> code, int number)
        {
            int end = code.IndexOf(' ');
            Command = (end < 0 ? code : code[..end]).ToString().ToUpperInvariant();
            if (Command is not ("G0" or "G1" or "G00" or "G01" or "G28" or "G92"))
            {
                return;
            }

            var rest = end < 0 ? default : code[end..];
            while (!(rest = rest.TrimStart()).IsEmpty)
            {
                int length = rest.IndexOf(' ');
                var word = length < 0 ? rest : rest[..length];
                rest = length < 0 ? default : rest[length..];
                char letter = char.ToUpperInvariant(word[0]);
                if (letter is not ('X' or 'Y' or 'Z' or 'E' or 'F'))
                {
                    continue;
                }

                double value = 0;
                bool homing = Command == "G28" && word.Length == 1;
                if (!homing && (!double.TryParse(word[1..], NumberStyles.Float, CultureInfo.InvariantCulture, out value) || !double.IsFinite(value)))
                {
                    throw new GcodeFormatException($"第 {number} 行的「{word}」不是有效的數值。");
                }

                switch (letter)
                {
                    case 'X': X = value; break;
                    case 'Y': Y = value; break;
                    case 'Z': Z = value; break;
                    case 'E': E = value; break;
                    default: F = value; break;
                }
            }
        }
    }
}
