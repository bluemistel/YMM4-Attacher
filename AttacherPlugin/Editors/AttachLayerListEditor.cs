using System.Collections.Immutable;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Controls;

namespace AttacherPlugin.Editors;

/// <summary>画像・動画の一覧と、選択中の項目の設定欄を表示する。</summary>
[AttributeUsage(AttributeTargets.Property)]
internal sealed class AttachLayerListEditorAttribute : PropertyEditorAttribute2
{
    public AttachLayerListEditorAttribute()
    {
        PropertyEditorSize = PropertyEditorSize.FullWidth;
    }

    public override FrameworkElement Create() => new AttachLayerListEditor();

    public override void SetBindings(FrameworkElement control, ItemProperty[] itemProperties)
    {
        if (control is AttachLayerListEditor editor)
            editor.Targets = [.. itemProperties.Select(p => p.PropertyOwner).OfType<AttacherEffect>().Distinct()];
    }

    public override void ClearBindings(FrameworkElement control)
    {
        if (control is AttachLayerListEditor editor)
            editor.Targets = [];
    }
}

internal sealed class AttachLayerListEditor : UserControl, IPropertyEditorControl2
{
    readonly ListBox listBox;
    readonly TextBlock dropHint;
    readonly TextBlock messageText;
    readonly Panel buttons;
    readonly Button applyPlayModeButton;
    readonly PropertiesEditor layerEditor;
    AttacherEffect[] targets = [];
    IEditorInfo? editorInfo;
    bool isRefreshing;

    public event EventHandler? BeginEdit;
    public event EventHandler? EndEdit;

    AttacherEffect? Target => targets.Length == 1 ? targets[0] : null;

    public AttacherEffect[] Targets
    {
        get => targets;
        set
        {
            foreach (var t in targets)
                t.PropertyChanged -= Target_PropertyChanged;
            targets = value;
            foreach (var t in targets)
                t.PropertyChanged += Target_PropertyChanged;
            RefreshList(keepSelection: false);
        }
    }

    public AttachLayerListEditor()
    {
        listBox = new ListBox
        {
            MinHeight = 56,
            MaxHeight = 120,
            Margin = new Thickness(2),
            DisplayMemberPath = nameof(AttachLayer.DisplayName),
            AllowDrop = true,
            ToolTip = "画像・動画をドロップすると一覧に追加する。一覧の項目の上にドロップするとファイルを差し替える",
        };
        listBox.DragEnter += ListBox_DragOver;
        listBox.DragOver += ListBox_DragOver;
        listBox.Drop += ListBox_Drop;

        dropHint = new TextBlock
        {
            Text = "ここに画像・動画をドラッグ＆ドロップ",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.6,
            IsHitTestVisible = false,
        };
        var listHost = new Grid();
        listHost.Children.Add(listBox);
        listHost.Children.Add(dropHint);
        listBox.SelectionChanged += (_, _) =>
        {
            if (!isRefreshing)
                ShowSelectedLayer();
        };

        buttons = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        buttons.Children.Add(CreateButton("複製", DuplicateLayer, "選択中の画像・動画を複製する"));
        buttons.Children.Add(CreateButton("削除", RemoveLayer, "選択中の画像・動画を削除する"));
        buttons.Children.Add(CreateButton("上へ", () => MoveLayer(-1), "選択中の画像・動画を一覧の上へ移動する（奥に表示される）"));
        buttons.Children.Add(CreateButton("下へ", () => MoveLayer(1), "選択中の画像・動画を一覧の下へ移動する（手前に表示される）"));

        applyPlayModeButton = CreateButton("再生終了後をすべてに適用", ApplyPlayModeToAll, "選択中の画像・動画の「再生終了後」と「停止フレーム」を、一覧のすべての画像・動画に設定する");
        buttons.Children.Add(applyPlayModeButton);

        messageText = new TextBlock
        {
            Margin = new Thickness(4),
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
        };

        layerEditor = new PropertiesEditor { Margin = new Thickness(8, 0, 0, 0) };
        layerEditor.BeginEdit += (_, _) => BeginEdit?.Invoke(this, EventArgs.Empty);
        layerEditor.EndEdit += (_, _) => EndEdit?.Invoke(this, EventArgs.Empty);

        var panel = new StackPanel();
        panel.Children.Add(listHost);
        panel.Children.Add(buttons);
        panel.Children.Add(messageText);
        panel.Children.Add(layerEditor);
        Content = panel;

        Unloaded += (_, _) =>
        {
            foreach (var t in targets)
                t.PropertyChanged -= Target_PropertyChanged;
        };
        Loaded += (_, _) =>
        {
            foreach (var t in targets)
            {
                t.PropertyChanged -= Target_PropertyChanged;
                t.PropertyChanged += Target_PropertyChanged;
            }
        };
    }

    static Button CreateButton(string text, Action action, string toolTip)
    {
        var button = new Button
        {
            Content = text,
            Margin = new Thickness(2),
            Padding = new Thickness(8, 2, 8, 2),
            ToolTip = toolTip,
        };
        button.Click += (_, _) => action();
        return button;
    }

    void Target_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // 元に戻す・やり直し・プリセットの読み込みで一覧が置き換わったとき
        if (e.PropertyName == nameof(AttacherEffect.Layers))
            Dispatcher.BeginInvoke(() => RefreshList(keepSelection: true));
    }

    void RefreshList(bool keepSelection)
    {
        var target = Target;
        int index = keepSelection ? listBox.SelectedIndex : 0;

        isRefreshing = true;
        try
        {
            listBox.ItemsSource = target?.Layers;
            if (target is not null && target.Layers.Count > 0)
                listBox.SelectedIndex = Math.Clamp(index, 0, target.Layers.Count - 1);
        }
        finally
        {
            isRefreshing = false;
        }

        bool editable = target is not null;
        listBox.IsEnabled = editable;
        buttons.IsEnabled = editable && target!.Layers.Count > 0;
        applyPlayModeButton.IsEnabled = editable && target!.Layers.Count > 1;
        dropHint.Visibility = editable && target!.Layers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (targets.Length > 1)
        {
            messageText.Text = "複数の「アタッチャー」を選択しているときは、画像・動画の一覧を編集できません。";
            messageText.Visibility = Visibility.Visible;
        }
        else
        {
            messageText.Visibility = Visibility.Collapsed;
        }
        ShowSelectedLayer();
    }

    void ShowSelectedLayer()
    {
        var layer = listBox.SelectedItem as AttachLayer;
        if (ReferenceEquals(layerEditor.Target, layer))
            return;
        layerEditor.Target = layer;
        layerEditor.Visibility = layer is null ? Visibility.Collapsed : Visibility.Visible;
        layerEditor.SetEditorInfo(editorInfo);
    }

    static string[] GetDroppedFiles(DragEventArgs e)
        => e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files
            ? [.. files.Where(File.Exists)]
            : [];

    void ListBox_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = Target is not null && GetDroppedFiles(e).Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>一覧の項目の上に1ファイルをドロップしたらその項目のファイルを差し替え、それ以外は項目を追加する。</summary>
    void ListBox_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var target = Target;
        var files = GetDroppedFiles(e);
        if (target is null || files.Length == 0)
            return;

        if (files.Length == 1 && FindLayerAt(e.OriginalSource as DependencyObject) is { } layer)
        {
            BeginEdit?.Invoke(this, EventArgs.Empty);
            layer.FilePath = files[0];
            EndEdit?.Invoke(this, EventArgs.Empty);
            listBox.SelectedItem = layer;
            return;
        }

        var added = files.Select(path => new AttachLayer { FilePath = path }).ToList();
        int insertAt = target.Layers.Count;
        Edit(target, target.Layers.AddRange(added));
        listBox.SelectedIndex = insertAt;
    }

    AttachLayer? FindLayerAt(DependencyObject? element)
    {
        while (element is not null && element is not ListBoxItem && !ReferenceEquals(element, listBox))
            element = element is Visual or System.Windows.Media.Media3D.Visual3D
                ? System.Windows.Media.VisualTreeHelper.GetParent(element)
                : LogicalTreeHelper.GetParent(element);
        return (element as ListBoxItem)?.DataContext as AttachLayer;
    }

    void DuplicateLayer()
    {
        var target = Target;
        if (target is null || listBox.SelectedItem is not AttachLayer layer)
            return;
        int index = target.Layers.IndexOf(layer);
        var copy = AttacherEffect.CloneLayer(layer);
        Edit(target, target.Layers.Insert(index + 1, copy));
        listBox.SelectedIndex = index + 1;
    }

    void RemoveLayer()
    {
        var target = Target;
        if (target is null || listBox.SelectedItem is not AttachLayer layer)
            return;
        int index = target.Layers.IndexOf(layer);
        Edit(target, target.Layers.RemoveAt(index));
        if (target.Layers.Count > 0)
            listBox.SelectedIndex = Math.Min(index, target.Layers.Count - 1);
    }

    void ApplyPlayModeToAll()
    {
        var target = Target;
        if (target is null || listBox.SelectedItem is not AttachLayer source)
            return;
        BeginEdit?.Invoke(this, EventArgs.Empty);
        foreach (var layer in target.Layers)
        {
            layer.PlayMode = source.PlayMode;
            layer.StopFrame = source.StopFrame;
        }
        EndEdit?.Invoke(this, EventArgs.Empty);
    }

    void MoveLayer(int delta)
    {
        var target = Target;
        if (target is null || listBox.SelectedItem is not AttachLayer layer)
            return;
        int index = target.Layers.IndexOf(layer);
        int newIndex = index + delta;
        if (newIndex < 0 || newIndex >= target.Layers.Count)
            return;
        Edit(target, target.Layers.RemoveAt(index).Insert(newIndex, layer));
        listBox.SelectedIndex = newIndex;
    }

    void Edit(AttacherEffect target, ImmutableList<AttachLayer> layers)
    {
        BeginEdit?.Invoke(this, EventArgs.Empty);
        target.Layers = layers;
        EndEdit?.Invoke(this, EventArgs.Empty);
        // PropertyChanged から非同期で再表示されるのを待たずに一覧を更新して、直後の選択を効かせる
        RefreshList(keepSelection: true);
    }

    public void SetEditorInfo(IEditorInfo? info)
    {
        editorInfo = info;
        layerEditor.SetEditorInfo(info);
    }

    public void SetFocus() => listBox.Focus();
}
