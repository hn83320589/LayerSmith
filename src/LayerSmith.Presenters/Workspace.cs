using LayerSmith.Core.Geometry;
using LayerSmith.Core.Jobs;
using LayerSmith.Core.Placement;
using LayerSmith.Core.Planning;
using LayerSmith.Core.Repair;
using LayerSmith.Core.Settings;

namespace LayerSmith.Presenters;

/// <summary>工作區中的一個模型。不可變：移動模型時換成新的物件，背景工作拿到的永遠是一致的快照。</summary>
public sealed class ModelEntry
{
    private readonly Lazy<TriangleBvh> _tree;

    public ModelEntry(string name, RepairedModel source, ModelPlacement placement)
        : this(name, source, placement, new Lazy<TriangleBvh>(() => new TriangleBvh(source.Mesh)))
    {
    }

    private ModelEntry(string name, RepairedModel source, ModelPlacement placement, Lazy<TriangleBvh> tree)
    {
        (Name, Source, Placement, _tree) = (name, source, placement, tree);
        Transform = placement.TransformOf(source.Mesh);
        PlacedMesh = source.Mesh.Map(Transform.Apply);
        PlacedBounds = PlacedMesh.ComputeBounds();
    }

    public string Name { get; }
    public RepairedModel Source { get; }
    public ModelPlacement Placement { get; }
    public PlacementTransform Transform { get; }
    public Mesh PlacedMesh { get; }
    public Bounds3 PlacedBounds { get; }

    public RepairedModel Placed => Source with { Mesh = PlacedMesh };

    public ModelEntry With(ModelPlacement placement) => new(Name, Source, placement, _tree);

    /// <summary>找出射線碰到的面；在模型原始座標中計算，移動模型後不必重建搜尋樹。</summary>
    public (double Distance, Vec3 WorldNormal)? Pick(Vec3 origin, Vec3 direction)
    {
        var localDirection = Transform.Rotation.Undo(direction) * (1 / Transform.Scale); // 不正規化，距離才能跨模型比較。
        return _tree.Value.Raycast(Transform.ToLocal(origin), localDirection) is { } hit
            ? (hit.Distance, Transform.Rotation.Apply(Source.Mesh.NormalOf(hit.Triangle)))
            : null;
    }
}

/// <summary>可供預覽的內容：剛切好的結果，或由檔案讀回的 G-code（此時 Outcome 為 null）。</summary>
public sealed record PreviewContent(string Title, PrintPlan Plan, double FilamentMm, double Seconds, IReadOnlyList<string> Notes, SliceOutcome? Outcome = null);

/// <summary>各 Presenter 共用的狀態。只在畫面執行緒存取。</summary>
public sealed class Workspace
{
    private readonly List<ModelEntry> _models = [];
    private ProfileLibrary _library = new();

    public event Action? ModelsChanged;
    public event Action? SelectionChanged;
    public event Action? LibraryChanged;
    public event Action? PreviewChanged;

    public IReadOnlyList<ModelEntry> Models => _models;

    /// <summary>目前選取的模型編號，沒有時為 −1。</summary>
    public int SelectedIndex { get; private set; } = -1;

    public ModelEntry? Selected => SelectedIndex >= 0 ? _models[SelectedIndex] : null;

    public PreviewContent? Preview { get; private set; }

    /// <summary>模型或設定每次變更就加一，用來判斷切片結果是否過期。</summary>
    public int Revision { get; private set; }

    public ProfileLibrary Library
    {
        get => _library;
        set
        {
            _library = value;
            Invalidate();
            LibraryChanged?.Invoke();
        }
    }

    public BuildVolume Volume => new(Library.CurrentPrinter.BedX, Library.CurrentPrinter.BedY, Library.CurrentPrinter.BedZ);

    public void Add(string name, RepairedModel model)
    {
        var size = model.Mesh.ComputeBounds().Size;
        var (x, y) = SpotFinder.Find(size, [.. _models.Select(m => m.PlacedBounds)], Volume);
        _models.Add(new ModelEntry(name, model, new ModelPlacement(x, y)));
        SelectedIndex = _models.Count - 1;
        OnModelsChanged();
    }

    public void RemoveSelected()
    {
        if (Selected is null)
        {
            return;
        }

        _models.RemoveAt(SelectedIndex);
        SelectedIndex = Math.Min(SelectedIndex, _models.Count - 1);
        OnModelsChanged();
    }

    public void Select(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _models.Count);
        if (index != SelectedIndex)
        {
            SelectedIndex = index;
            SelectionChanged?.Invoke();
        }
    }

    public void PlaceSelected(ModelPlacement placement)
    {
        if (Selected is { } model && model.Placement != placement)
        {
            _models[SelectedIndex] = model.With(placement);
            OnModelsChanged();
        }
    }

    public void SetPreview(PreviewContent? preview)
    {
        Preview = preview;
        PreviewChanged?.Invoke();
    }

    private void OnModelsChanged()
    {
        Invalidate();
        ModelsChanged?.Invoke();
        SelectionChanged?.Invoke();
    }

    /// <summary>切片結果與目前的模型、設定不再相符，必須重切；由檔案開啟的 G-code 不受影響。</summary>
    private void Invalidate()
    {
        Revision++;
        if (Preview?.Outcome is not null)
        {
            SetPreview(null);
        }
    }
}
