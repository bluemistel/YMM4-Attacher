using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using YukkuriMovieMaker.Commons;

namespace AttacherPlugin.Editors;

/// <summary>プリセットの選択・新規作成・複製・保存・名前変更・削除を行う欄を表示する。</summary>
[AttributeUsage(AttributeTargets.Property)]
internal sealed class PresetPanelAttribute : PropertyEditorAttribute2
{
    readonly PresetKind kind;

    public PresetPanelAttribute(PresetKind kind)
    {
        this.kind = kind;
        PropertyEditorSize = PropertyEditorSize.FullWidth;
    }

    public override FrameworkElement Create() => new PresetPanel(kind);

    public override void SetBindings(FrameworkElement control, ItemProperty[] itemProperties)
    {
        if (control is PresetPanel panel)
            panel.Targets = [.. itemProperties.Select(p => p.PropertyOwner).OfType<AttacherEffect>().Distinct()];
    }

    public override void ClearBindings(FrameworkElement control)
    {
        if (control is PresetPanel panel)
            panel.Targets = [];
    }
}

/// <summary>
/// プリセットは「新規」で名前を付けて作ってから中身を設定する。
/// 一覧で選ぶとすぐにエフェクトへ反映し、エフェクトで変えた内容は「保存」でプリセットに上書きする。
/// </summary>
internal sealed class PresetPanel : UserControl, IPropertyEditorControl
{
    readonly PresetKind kind;
    readonly ComboBox presetBox;
    readonly Button saveButton;
    readonly Button[] selectionButtons;
    readonly DispatcherTimer dirtyTimer;
    AttacherEffect[] targets = [];
    bool isUpdatingSelection;

    public event EventHandler? BeginEdit;
    public event EventHandler? EndEdit;

    string KindLabel => kind == PresetKind.Anchor ? "基準点プリセット" : "アタッチプリセット";

    AttacherEffect? Primary => targets.FirstOrDefault();

    public AttacherEffect[] Targets
    {
        get => targets;
        set
        {
            targets = value;
            RefreshNames();
        }
    }

    public PresetPanel(PresetKind kind)
    {
        this.kind = kind;

        presetBox = new ComboBox
        {
            Margin = new Thickness(2),
            ToolTip = $"選んだ{KindLabel}をすぐに反映する",
        };
        presetBox.SelectionChanged += PresetBox_SelectionChanged;

        var newButton = CreateButton("新規", CreateNew, $"名前を付けて{KindLabel}を新しく作る");
        var duplicateButton = CreateButton("複製", Duplicate, $"今の設定を別の名前の{KindLabel}として保存する");
        saveButton = CreateButton("保存", Save, $"今の設定を選択中の{KindLabel}に上書きする");
        var renameButton = CreateButton("名前変更", Rename, $"選択中の{KindLabel}の名前を変える");
        var deleteButton = CreateButton("削除", Delete, $"選択中の{KindLabel}を削除する");
        selectionButtons = [duplicateButton, renameButton, deleteButton];

        var buttons = new UniformGrid { Rows = 1, Columns = 5 };
        foreach (var button in new[] { newButton, duplicateButton, saveButton, renameButton, deleteButton })
            buttons.Children.Add(button);

        var panel = new StackPanel();
        panel.Children.Add(presetBox);
        panel.Children.Add(buttons);
        Content = panel;

        // エフェクトの値を変えたあとに「保存」を押せるようにするため、保存済みの内容と定期的に比べる
        dirtyTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
        dirtyTimer.Tick += (_, _) => UpdateButtons();

        Loaded += (_, _) =>
        {
            PresetStore.Changed += PresetStore_Changed;
            dirtyTimer.Start();
            RefreshNames();
        };
        Unloaded += (_, _) =>
        {
            PresetStore.Changed -= PresetStore_Changed;
            dirtyTimer.Stop();
        };
    }

    static Button CreateButton(string text, Action action, string toolTip)
    {
        var button = new Button
        {
            Content = text,
            Margin = new Thickness(2),
            Padding = new Thickness(2),
            ToolTip = toolTip,
        };
        ToolTipService.SetShowOnDisabled(button, true);
        button.Click += (_, _) => action();
        return button;
    }

    void PresetStore_Changed(object? sender, EventArgs e) => Dispatcher.BeginInvoke(RefreshNames);

    string GetCurrentName(AttacherEffect effect)
        => kind == PresetKind.Anchor ? effect.AnchorPresetName : effect.AttachPresetName;

    string SelectedName => Primary is { } t ? GetCurrentName(t) : string.Empty;

    bool HasSelectedPreset => SelectedName.Length > 0 && PresetStore.Exists(kind, SelectedName);

    /// <summary>プリセットの一覧を読み直し、エフェクトが使っているプリセットを選択状態にする。</summary>
    void RefreshNames()
    {
        isUpdatingSelection = true;
        try
        {
            presetBox.ItemsSource = PresetStore.GetNames(kind);
            presetBox.SelectedItem = HasSelectedPreset ? SelectedName : null;
        }
        finally
        {
            isUpdatingSelection = false;
        }
        UpdateButtons();
    }

    void UpdateButtons()
    {
        bool hasTarget = targets.Length > 0;
        bool hasSelection = hasTarget && HasSelectedPreset;
        foreach (var button in selectionButtons)
            button.IsEnabled = hasSelection;
        saveButton.IsEnabled = hasSelection && IsDirty();
        presetBox.IsEnabled = hasTarget;
    }

    /// <summary>エフェクトの設定が、選択中のプリセットに保存されている内容と違うか。</summary>
    bool IsDirty()
    {
        var target = Primary;
        var name = SelectedName;
        if (target is null || name.Length == 0)
            return false;
        var saved = PresetStore.GetContent(kind, name);
        return saved is not null && saved != PresetStore.ToContent(CreatePreset(target, name));
    }

    object CreatePreset(AttacherEffect target, string name)
        => kind == PresetKind.Anchor ? target.CreateAnchorPreset(name) : target.CreateAttachPreset(name);

    void SavePreset(object preset)
    {
        if (preset is AnchorPreset anchor)
            PresetStore.Save(anchor);
        else
            PresetStore.Save((AttachPreset)preset);
    }

    void PresetBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (isUpdatingSelection || presetBox.SelectedItem is not string name || name == SelectedName)
            return;
        if (!ConfirmDiscardChanges())
        {
            RefreshNames();
            return;
        }
        Apply(name);
    }

    /// <summary>未保存の変更があれば保存するか尋ねる。続けてよければ true。</summary>
    bool ConfirmDiscardChanges()
    {
        if (!HasSelectedPreset || !IsDirty())
            return true;
        var result = MessageBox.Show(
            $"「{SelectedName}」の変更を保存しますか？",
            KindLabel, MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (result == MessageBoxResult.Cancel)
            return false;
        if (result == MessageBoxResult.Yes)
            return TrySave(() => SavePreset(CreatePreset(Primary!, SelectedName)));
        return true;
    }

    void Apply(string name)
    {
        if (kind == PresetKind.Anchor)
        {
            if (PresetStore.FindAnchor(name) is { } preset)
                Edit(t => t.ApplyAnchor(preset));
        }
        else
        {
            if (PresetStore.FindAttach(name) is { } preset)
                Edit(t => t.ApplyAttach(preset));
        }
        RefreshNames();
    }

    void CreateNew()
    {
        if (targets.Length == 0 || !ConfirmDiscardChanges())
            return;
        var name = AskName($"新しい{KindLabel}の名前", string.Empty);
        if (name is null)
            return;

        // 新規のプリセットは初期値（画像・動画なし／基準点はアイテムの中心）から始める
        object preset = kind == PresetKind.Anchor
            ? new AnchorPreset { Name = name }
            : new AttachPreset { Name = name };
        if (!TrySave(() => SavePreset(preset)))
            return;
        Apply(name);
    }

    void Duplicate()
    {
        var target = Primary;
        if (target is null)
            return;
        var name = AskName($"複製した{KindLabel}の名前", $"{SelectedName}のコピー");
        if (name is null)
            return;
        if (!TrySave(() => SavePreset(CreatePreset(target, name))))
            return;
        Edit(t => SetName(t, name));
        RefreshNames();
    }

    void Save()
    {
        var target = Primary;
        if (target is null || !HasSelectedPreset)
            return;
        TrySave(() => SavePreset(CreatePreset(target, SelectedName)));
        UpdateButtons();
    }

    void Rename()
    {
        if (!HasSelectedPreset)
            return;
        var oldName = SelectedName;
        var name = AskName($"{KindLabel}の新しい名前", oldName);
        if (name is null || name == oldName)
            return;
        if (!TrySave(() => PresetStore.Rename(kind, oldName, name)))
            return;
        Edit(t =>
        {
            if (GetCurrentName(t) == oldName)
                SetName(t, name);
        });
        RefreshNames();
    }

    void Delete()
    {
        if (!HasSelectedPreset)
            return;
        var name = SelectedName;
        if (MessageBox.Show($"「{name}」を削除しますか？\nこのエフェクトの設定はそのまま残ります。", KindLabel, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        if (!TrySave(() => PresetStore.Delete(kind, name)))
            return;
        Edit(t => SetName(t, string.Empty));
        RefreshNames();
    }

    void SetName(AttacherEffect target, string name)
    {
        if (kind == PresetKind.Anchor)
            target.AnchorPresetName = name;
        else
            target.AttachPresetName = name;
    }

    /// <summary>名前を入力させる。キャンセルされたか、使えない名前なら null。</summary>
    string? AskName(string title, string initial)
    {
        while (true)
        {
            var name = NameInputDialog.Show(Window.GetWindow(this), title, initial)?.Trim();
            if (string.IsNullOrEmpty(name))
                return null;
            if (!PresetStore.Exists(kind, name))
                return name;
            MessageBox.Show($"「{name}」はすでにあります。別の名前を入力してください。", KindLabel, MessageBoxButton.OK, MessageBoxImage.Information);
            initial = name;
        }
    }

    bool TrySave(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"プリセットを保存できませんでした。\n{ex.Message}", KindLabel, MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    void Edit(Action<AttacherEffect> action)
    {
        BeginEdit?.Invoke(this, EventArgs.Empty);
        foreach (var target in targets)
            action(target);
        EndEdit?.Invoke(this, EventArgs.Empty);
    }

    public void SetFocus() => presetBox.Focus();
}
