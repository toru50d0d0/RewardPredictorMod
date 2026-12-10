using Godot;

namespace RewardPredictorMod;

public static class SnapshotHistoryTab
{
    private static ItemList? _snapshotList;
    private static RichTextLabel? _snapshotDetailLabel;

    public static VBoxContainer CreateContent()
    {
        var container = new VBoxContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            Visible = false
        };

        var panel = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        panel.AddThemeStyleboxOverride("panel", DetailedModalWindow.CreateSubBoxStyle());

        var vbox = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        vbox.AddThemeConstantOverride("separation", 10);

        var title = new Label
        {
            Text = "📸 過去フロア時点の予測スナップショット（クリックで当時の予測を表示）"
        };
        title.AddThemeFontSizeOverride("font_size", 17);
        title.AddThemeColorOverride("font_color", new Color(0.95f, 0.85f, 0.45f));
        vbox.AddChild(title);

        var splitHBox = new HBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        splitHBox.AddThemeConstantOverride("separation", 12);

        _snapshotList = new ItemList
        {
            CustomMinimumSize = new Vector2(420, 0),
            SizeFlagsHorizontal = Control.SizeFlags.Fill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        _snapshotList.AddThemeFontSizeOverride("font_size", 14);
        _snapshotList.ItemSelected += OnSnapshotSelected;

        _snapshotDetailLabel = new RichTextLabel
        {
            BbcodeEnabled = true,
            Text = "左のリストから過去のタイミングを選択すると、\nその時点で数戦先までどう予測していたかがここに表示されます。",
            ScrollFollowing = false,
            SelectionEnabled = true,
            CustomMinimumSize = new Vector2(10, 0),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        _snapshotDetailLabel.AddThemeFontSizeOverride("normal_font_size", 15);
        _snapshotDetailLabel.AddThemeColorOverride("default_color", new Color(0.90f, 0.93f, 0.96f));

        splitHBox.AddChild(_snapshotList);
        splitHBox.AddChild(_snapshotDetailLabel);
        vbox.AddChild(splitHBox);

        panel.AddChild(vbox);
        container.AddChild(panel);
        return container;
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
        if (_snapshotList == null || !GodotObject.IsInstanceValid(_snapshotList)) return;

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
            if (previousSelectedIdx < 0)
            {
                _snapshotList.Select(0);
                OnSnapshotSelected(0);
            }
            else
            {
                int restoredIdx = previousSelectedIdx + 1;
                if (restoredIdx >= _snapshotList.ItemCount) restoredIdx = 0;
                _snapshotList.Select(restoredIdx);
                OnSnapshotSelected(restoredIdx);
            }
        }
    }
}
