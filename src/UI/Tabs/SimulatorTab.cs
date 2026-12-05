using System;
using System.Collections.Generic;
using Godot;

namespace RewardPredictorMod;

public static class SimulatorTab
{
    private static InteractiveMapController? _mapController;
    private static RichTextLabel? _futureTextLabel;
    private static VBoxContainer? _choicesContainer;
    private static ItemList? _snapshotList;
    private static RichTextLabel? _snapshotDetailLabel;
    private static VBoxContainer? _container;

    public static VBoxContainer CreateContent()
    {
        _container = new VBoxContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        var contentHBox = new HBoxContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        contentHBox.AddThemeConstantOverride("separation", 12);

        // 1. 左カラム：インタラクティブActマップ
        var mapPanel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(400, 0),
            SizeFlagsHorizontal = Control.SizeFlags.Fill
        };
        mapPanel.AddThemeStyleboxOverride("panel", DetailedModalWindow.CreateSubBoxStyle());

        var mapVBox = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        mapVBox.AddThemeConstantOverride("separation", 6);

        var mapHeaderHBox = new HBoxContainer();
        var mapTitle = new Label
        {
            Text = "🗺️ Actマップ（右ドラッグでルート指定）",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        mapTitle.AddThemeFontSizeOverride("font_size", 15);
        mapTitle.AddThemeColorOverride("font_color", new Color(0.90f, 0.93f, 0.98f));

        var clearRouteBtn = new Button
        {
            Text = "ルート解除",
            CustomMinimumSize = new Vector2(90, 26)
        };
        clearRouteBtn.AddThemeFontSizeOverride("font_size", 13);
        clearRouteBtn.Pressed += () => _mapController?.ClearRoute();

        mapHeaderHBox.AddChild(mapTitle);
        mapHeaderHBox.AddChild(clearRouteBtn);
        mapVBox.AddChild(mapHeaderHBox);

        _mapController = new InteractiveMapController();
        mapVBox.AddChild(_mapController.Canvas);
        mapPanel.AddChild(mapVBox);

        // 2. 中央カラム：選択ルートの予測 ＆ ネオー選択肢ボタンエリア
        var centerPanel = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        centerPanel.AddThemeStyleboxOverride("panel", DetailedModalWindow.CreateSubBoxStyle());

        var centerVBox = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        centerVBox.AddThemeConstantOverride("separation", 8);

        // ネオー選択肢ボタン群を配置するコンテナ
        _choicesContainer = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        centerVBox.AddChild(_choicesContainer);

        _futureTextLabel = new RichTextLabel
        {
            Text = PredictionManager.DetailedFutureText,
            ScrollFollowing = false,
            SelectionEnabled = true,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        _futureTextLabel.AddThemeFontSizeOverride("normal_font_size", 15);
        _futureTextLabel.AddThemeColorOverride("default_color", new Color(0.95f, 0.93f, 0.88f));
        centerVBox.AddChild(_futureTextLabel);

        centerPanel.AddChild(centerVBox);

        // 3. 右カラム：過去フロア時点のスナップショット履歴
        var rightPanel = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        rightPanel.AddThemeStyleboxOverride("panel", DetailedModalWindow.CreateSubBoxStyle());

        var rightVBox = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        rightVBox.AddThemeConstantOverride("separation", 8);

        var historyTitle = new Label
        {
            Text = "📜 過去フロア時点の予測スナップショット（クリックで当時の予測を表示）"
        };
        historyTitle.AddThemeFontSizeOverride("font_size", 14);
        historyTitle.AddThemeColorOverride("font_color", new Color(0.85f, 0.90f, 0.98f));
        rightVBox.AddChild(historyTitle);

        _snapshotList = new ItemList
        {
            CustomMinimumSize = new Vector2(0, 170),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _snapshotList.AddThemeFontSizeOverride("font_size", 13);
        _snapshotList.ItemSelected += OnSnapshotSelected;
        rightVBox.AddChild(_snapshotList);

        _snapshotDetailLabel = new RichTextLabel
        {
            Text = "上のリストから過去のタイミングを選択すると、\nその時点で数戦先までどう予測していたかがここに表示されます。",
            ScrollFollowing = false,
            SelectionEnabled = true,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        _snapshotDetailLabel.AddThemeFontSizeOverride("normal_font_size", 14);
        _snapshotDetailLabel.AddThemeColorOverride("default_color", new Color(0.85f, 0.90f, 0.95f));
        rightVBox.AddChild(_snapshotDetailLabel);

        rightPanel.AddChild(rightVBox);

        contentHBox.AddChild(mapPanel);
        contentHBox.AddChild(centerPanel);
        contentHBox.AddChild(rightPanel);
        _container.AddChild(contentHBox);

        return _container;
    }

    private static void OnSnapshotSelected(long index)
    {
        if (_snapshotDetailLabel == null || !GodotObject.IsInstanceValid(_snapshotDetailLabel)) return;

        int idx = (int)index;
        if (idx >= 0 && idx < PredictionManager.Snapshots.Count)
        {
            var snap = PredictionManager.Snapshots[idx];
            _snapshotDetailLabel.Text = snap.DetailedMultiStepText;
        }
    }

    public static void Refresh()
    {
        if (_mapController != null && GodotObject.IsInstanceValid(_mapController.Canvas))
        {
            _mapController.SetRunState(PredictionManager.LastPlayer?.RunState);
        }

        if (_futureTextLabel != null && GodotObject.IsInstanceValid(_futureTextLabel))
        {
            _futureTextLabel.Text = PredictionManager.DetailedFutureText;
        }

        // ★ ネオー選択肢ボタンの動的生成と表示切替（IsNeowActive が true のみ表示）
        if (_choicesContainer != null && GodotObject.IsInstanceValid(_choicesContainer))
        {
            foreach (Node child in _choicesContainer.GetChildren())
            {
                child.QueueFree();
            }

            var options = PredictionManager.NeowOptionNames;
            if (PredictionManager.IsNeowActive && options != null && options.Count > 0)
            {
                _choicesContainer.Visible = true;

                var label = new Label { Text = "🔮 ネオーレリック選択（クリックで予測切替）:" };
                label.AddThemeFontSizeOverride("font_size", 13);
                label.AddThemeColorOverride("font_color", new Color(0.90f, 0.82f, 0.45f));
                _choicesContainer.AddChild(label);

                var btnHBox = new HBoxContainer();
                btnHBox.AddThemeConstantOverride("separation", 6);

                for (int i = 0; i < options.Count; i++)
                {
                    int capturedIndex = i;
                    string optName = options[i];
                    bool isSelected = (i == PredictionManager.SelectedNeowIndex);

                    var btn = new Button
                    {
                        Text = (isSelected ? "★ " : "") + optName,
                        CustomMinimumSize = new Vector2(100, 30),
                        SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
                    };
                    btn.AddThemeFontSizeOverride("font_size", 13);

                    if (isSelected)
                    {
                        btn.Modulate = new Color(1.2f, 1.1f, 0.8f);
                    }

                    btn.Pressed += () =>
                    {
                        PredictionManager.SelectNeowOption(capturedIndex);
                    };

                    btnHBox.AddChild(btn);
                }
                _choicesContainer.AddChild(btnHBox);
            }
            else
            {
                _choicesContainer.Visible = false;
            }
        }

        if (_snapshotList != null && GodotObject.IsInstanceValid(_snapshotList))
        {
            int previousSelectedIdx = -1;
            var selectedItems = _snapshotList.GetSelectedItems();
            if (selectedItems.Length > 0)
            {
                previousSelectedIdx = (int)selectedItems[0];
            }

            _snapshotList.Clear();
            for (int i = 0; i < PredictionManager.Snapshots.Count; i++)
            {
                var snap = PredictionManager.Snapshots[i];
                _snapshotList.AddItem($"[{i + 1}] Floor {snap.Floor} - {snap.TriggerSource}");
            }

            if (PredictionManager.Snapshots.Count > 0)
            {
                if (previousSelectedIdx == -1)
                {
                    _snapshotList.Select(0);
                    OnSnapshotSelected(0);
                }
                else
                {
                    int restoredIdx = previousSelectedIdx + 1;
                    if (restoredIdx < _snapshotList.ItemCount)
                    {
                        _snapshotList.Select(restoredIdx);
                        OnSnapshotSelected(restoredIdx);
                    }
                    else
                    {
                        _snapshotList.Select(0);
                        OnSnapshotSelected(0);
                    }
                }
            }
        }
    }
}