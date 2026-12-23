using System.Globalization;

namespace LayerSmith.Reference;

public sealed record ReferencePath(int Layer, string Kind, List<(double X, double Y)> Points)
{
    public double Filament { get; set; }
    public bool AfterRetract { get; set; }
}

/// <summary>執行完某一行之後的累計值。Theory 由座標重新計算，不看檔案中的 E。</summary>
public readonly record struct ReferenceCheckpoint(int Line, double ExtrudedLength, double PathLength, int Layer);

/// <summary>
/// 獨立的 G-code 解譯器。逐行執行，不與正式程式碼共用任何型別或邏輯。
/// 起始與結束區段（以註解標示）只更新狀態，不列入路徑、用量與時間。
/// </summary>
public sealed class ReferenceGcode
{
    private double _x, _y, _z;
    private bool _custom;
    private string _kind = "";
    private int _layer = -1;
    private readonly List<(double Length, double Speed, double Ux, double Uy)> _run = [];

    public List<ReferencePath> Paths { get; } = [];
    public List<ReferenceCheckpoint> Checkpoints { get; } = [];

    /// <summary>只有 E 的移動，依序記錄；負值為回抽。</summary>
    public List<double> FilamentOnlyMoves { get; } = [];

    public List<(double Length, bool Retracted)> Travels { get; } = [];
    public Dictionary<int, double> LayerZ { get; } = [];
    public double Filament { get; private set; }
    public double Seconds { get; private set; }

    public static ReferenceGcode Run(string text, double acceleration)
    {
        var machine = new ReferenceGcode();
        string[] lines = text.Split('\n');
        double pathLength = 0;
        bool retracted = false;
        ReferencePath? path = null;
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (line.StartsWith(";LAYER:", StringComparison.Ordinal))
            {
                machine._layer = int.Parse(line[7..], CultureInfo.InvariantCulture);
            }
            else if (line.StartsWith(";TYPE:", StringComparison.Ordinal))
            {
                machine._kind = line[6..];
            }
            else if (line.EndsWith("_GCODE_BEGIN", StringComparison.Ordinal))
            {
                machine._custom = true;
            }
            else if (line.EndsWith("_GCODE_END", StringComparison.Ordinal))
            {
                machine._custom = false;
            }

            string[] words = line.Split(';')[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || machine._custom || words[0] is not ("G0" or "G1"))
            {
                continue;
            }

            double? Get(char letter) => words.Skip(1).Where(w => w[0] == letter)
                .Select(w => (double?)double.Parse(w[1..], NumberStyles.Float, CultureInfo.InvariantCulture)).FirstOrDefault();
            double x = Get('X') ?? machine._x, y = Get('Y') ?? machine._y, z = Get('Z') ?? machine._z;
            double? e = Get('E');
            double speed = (Get('F') ?? throw new FormatException($"第 {i + 1} 行沒有 F")) / 60;
            double length = Math.Sqrt((x - machine._x) * (x - machine._x) + (y - machine._y) * (y - machine._y));

            if (Get('X') is null && Get('Y') is null)
            {
                machine.FinishRun(acceleration);
                double distance = Math.Abs(e ?? z - machine._z);
                machine.Seconds += SegmentTime(distance, 0, 0, speed, acceleration);
                if (e is { } filamentOnly)
                {
                    machine.FilamentOnlyMoves.Add(filamentOnly);
                    machine.Filament += filamentOnly;
                    retracted = filamentOnly < 0;
                }
                else
                {
                    machine.LayerZ[machine._layer] = z;
                }
            }
            else
            {
                if (length > 0)
                {
                    machine._run.Add((length, speed, (x - machine._x) / length, (y - machine._y) / length));
                }

                if (e is { } extruded)
                {
                    path ??= new ReferencePath(machine._layer, machine._kind, [(machine._x, machine._y)]) { AfterRetract = machine._pathRetracted };
                    path.Points.Add((x, y));
                    path.Filament += extruded;
                    machine.Filament += extruded;
                    pathLength += length;
                    machine._netPrinted += extruded;
                    machine.Checkpoints.Add(new ReferenceCheckpoint(i + 1, machine._netPrinted, pathLength, machine._layer));
                }
                else
                {
                    if (path is not null)
                    {
                        machine.Paths.Add(path);
                        path = null;
                    }

                    machine.Travels.Add((length, retracted));
                    machine._pathRetracted = retracted;
                }
            }

            (machine._x, machine._y, machine._z) = (x, y, z);
        }

        if (path is not null)
        {
            machine.Paths.Add(path);
        }

        machine.FinishRun(acceleration);
        return machine;
    }

    private bool _pathRetracted;
    private double _netPrinted;

    /// <summary>
    /// 每個節點可達到的最高速度，直接取「所有節點的上限 + 兩者間距可改變的速度」之最小值：
    /// v² = min(cap² + 2a·|距離|)。不使用正反向掃描。
    /// </summary>
    private void FinishRun(double a)
    {
        int n = _run.Count;
        if (n == 0)
        {
            return;
        }

        var position = new double[n + 1];
        var cap = new double[n + 1];
        for (int i = 0; i < n; i++)
        {
            position[i + 1] = position[i] + _run[i].Length;
            if (i > 0)
            {
                double cos = _run[i - 1].Ux * _run[i].Ux + _run[i - 1].Uy * _run[i].Uy;
                cap[i] = Math.Min(_run[i - 1].Speed, _run[i].Speed) * Math.Max(0, Math.Min(1, cos));
            }
        }

        var speed = new double[n + 1];
        for (int i = 0; i <= n; i++)
        {
            double best = double.PositiveInfinity;
            for (int j = 0; j <= n; j++)
            {
                best = Math.Min(best, cap[j] * cap[j] + 2 * a * Math.Abs(position[i] - position[j]));
            }

            speed[i] = Math.Sqrt(best);
        }

        for (int i = 0; i < n; i++)
        {
            Seconds += SegmentTime(_run[i].Length, speed[i], speed[i + 1], _run[i].Speed, a);
        }

        _run.Clear();
    }

    /// <summary>分成加速、等速、減速三段分別計時。</summary>
    private static double SegmentTime(double length, double v0, double v1, double cruise, double a)
    {
        if (length == 0)
        {
            return 0;
        }

        double up = (cruise * cruise - v0 * v0) / (2 * a), down = (cruise * cruise - v1 * v1) / (2 * a);
        if (up + down <= length)
        {
            return (cruise - v0) / a + (length - up - down) / cruise + (cruise - v1) / a;
        }

        double accelerate = (length + (v1 * v1 - v0 * v0) / (2 * a)) / 2;
        double peak = Math.Sqrt(v0 * v0 + 2 * a * accelerate);
        return (peak - v0) / a + (peak - v1) / a;
    }
}
