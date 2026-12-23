using LayerSmith.Core.Settings;

namespace LayerSmith.Presenters;

/// <summary>編輯列印品質、印表機與材料設定檔。按下儲存前只改草稿。</summary>
public sealed class SettingsPresenter
{
    private readonly ISettingsView _view;
    private readonly IDialogs _dialogs;
    private readonly IProfileStore _store;
    private readonly Workspace _workspace;

    /// <summary>目前頁面中無法解讀的輸入；保留原文讓使用者修改。</summary>
    private readonly Dictionary<string, string> _unreadable = [];
    private ProfileLibrary _draft;
    private SettingsPage _page;

    /// <summary>以編號追蹤目前的設定檔；編輯名稱途中可能暫時與別筆同名，不能用名稱辨識。</summary>
    private int _printer, _material;

    public SettingsPresenter(ISettingsView view, IDialogs dialogs, IProfileStore store, Workspace workspace)
    {
        (_view, _dialogs, _store, _workspace, _draft) = (view, dialogs, store, workspace, workspace.Library);
        view.PageChosen += page => Navigate(() => _page = page);
        view.ProfileChosen += index => Navigate(() => Select(index));
        view.ProfileAdded += () => Navigate(Add);
        view.ProfileRemoved += Remove;
        view.FieldEdited += EditField;
        view.SaveRequested += Save;
    }

    public void Open()
    {
        _draft = _workspace.Library;
        _printer = _draft.Printers.ToList().IndexOf(_draft.CurrentPrinter);
        _material = _draft.Materials.ToList().IndexOf(_draft.CurrentMaterial);
        _page = SettingsPage.Quality;
        _unreadable.Clear();
        Show();
        _view.Open();
    }

    /// <summary>離開目前內容前，必須先改好無法解讀的欄位，否則輸入會無聲消失。</summary>
    private void Navigate(Action change)
    {
        if (_unreadable.Count == 0)
        {
            change();
        }

        Show();
    }

    private void Select(int index)
    {
        if (_page == SettingsPage.Printer)
        {
            _printer = index;
        }
        else if (_page == SettingsPage.Material)
        {
            _material = index;
        }
    }

    private void Add()
    {
        if (_page == SettingsPage.Printer)
        {
            var source = _draft.Printers[_printer];
            _draft = _draft with { Printers = [.. _draft.Printers, source with { Name = UniqueName(source.Name, _draft.Printers.Select(p => p.Name)) }] };
            _printer = _draft.Printers.Count - 1;
        }
        else if (_page == SettingsPage.Material)
        {
            var source = _draft.Materials[_material];
            _draft = _draft with { Materials = [.. _draft.Materials, source with { Name = UniqueName(source.Name, _draft.Materials.Select(m => m.Name)) }] };
            _material = _draft.Materials.Count - 1;
        }
    }

    private void Remove()
    {
        _unreadable.Clear();
        if (_page == SettingsPage.Printer && _draft.Printers.Count > 1)
        {
            _draft = _draft with { Printers = [.. _draft.Printers.Where((_, i) => i != _printer)] };
            _printer = Math.Min(_printer, _draft.Printers.Count - 1);
        }
        else if (_page == SettingsPage.Material && _draft.Materials.Count > 1)
        {
            _draft = _draft with { Materials = [.. _draft.Materials.Where((_, i) => i != _material)] };
            _material = Math.Min(_material, _draft.Materials.Count - 1);
        }

        Show();
    }

    private void EditField(string key, string text)
    {
        var edited = _page switch
        {
            SettingsPage.Quality => Apply(SettingFields.Quality, _draft.Settings) is { } s ? _draft with { Settings = s } : null,
            SettingsPage.Printer => Apply(SettingFields.Printer, _draft.Printers[_printer]) is { } p
                ? _draft with { Printers = Replace(_draft.Printers, _printer, p) } : null,
            _ => Apply(SettingFields.Material, _draft.Materials[_material]) is { } m
                ? _draft with { Materials = Replace(_draft.Materials, _material, m) } : null,
        };
        if (edited is null)
        {
            _unreadable[key] = text;
        }
        else
        {
            _unreadable.Remove(key);
            _draft = edited;
        }

        ShowErrors();

        T? Apply<T>(SettingField<T>[] fields, T target)
            where T : class => fields.Single(f => f.Key == key).Set(target, text);
    }

    private void Save()
    {
        if (Errors().Count > 0)
        {
            Show();
            return;
        }

        _draft = _draft with { SelectedPrinter = _draft.Printers[_printer].Name, SelectedMaterial = _draft.Materials[_material].Name };
        try
        {
            _store.Save(_draft);
        }
        catch (Exception ex) when (ErrorText.IsExpected(ex))
        {
            _dialogs.ShowError($"無法儲存設定：{ErrorText.Describe(ex)}");
            return;
        }

        _workspace.Library = _draft;
        _view.Close();
    }

    private void Show()
    {
        var (names, selected, rows) = _page switch
        {
            SettingsPage.Quality => (Array.Empty<string>(), -1, Rows(SettingFields.Quality, _draft.Settings)),
            SettingsPage.Printer => (_draft.Printers.Select(p => p.Name).ToArray(), _printer, Rows(SettingFields.Printer, _draft.Printers[_printer])),
            _ => (_draft.Materials.Select(m => m.Name).ToArray(), _material, Rows(SettingFields.Material, _draft.Materials[_material])),
        };
        _view.ShowPage(_page, names, selected, rows);
        ShowErrors();

        FieldRow[] Rows<T>(SettingField<T>[] fields, T source)
            where T : class =>
            [.. fields.Select(f => new FieldRow(f.Key, f.Label, f.Hint, f.Kind, _unreadable.GetValueOrDefault(f.Key) ?? f.Get(source), ErrorOf(f.Key, f.Label)))];
    }

    private void ShowErrors() => _view.ShowErrors(Errors());

    private IReadOnlyList<string> Errors()
    {
        var labels = SettingFields.Quality.Select(f => (f.Key, f.Label))
            .Concat(SettingFields.Printer.Select(f => (f.Key, f.Label)))
            .Concat(SettingFields.Material.Select(f => (f.Key, f.Label)));
        return [.. _unreadable.Keys.Select(k => ErrorOf(k, labels.First(l => l.Key == k).Label)!), .. _draft.Validate()];
    }

    private string? ErrorOf(string key, string label) =>
        _unreadable.TryGetValue(key, out string? text) ? $"{label}：「{text}」不是有效的數字。" : null;

    private static T[] Replace<T>(IReadOnlyList<T> items, int index, T updated) => [.. items.Select((item, i) => i == index ? updated : item)];

    private static string UniqueName(string name, IEnumerable<string> existing)
    {
        var used = existing.ToHashSet();
        return Enumerable.Range(2, used.Count + 1).Select(i => $"{name} ({i})").First(n => !used.Contains(n));
    }
}
