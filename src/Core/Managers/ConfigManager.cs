using System;
using System.IO;
using System.Reflection;
using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Logging;

namespace RewardPredictorMod;

public class UiConfig
{
    public float ButtonX { get; set; } = 20f;
    public float ButtonY { get; set; } = 68f;
    public bool AutoPopupEnabled { get; set; } = true;
    public bool UiLocked { get; set; } = false;
    public bool ShowButtonBar { get; set; } = true; // 常駐ボタンを表示するかどうか
    public float ModalScale { get; set; } = 1.0f;
    public float ModalOpacity { get; set; } = 0.96f;
}

public static class ConfigManager
{
    private static readonly string ConfigPath = Path.Combine(
        Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? ".",
        "ui_config.json"
    );

    public static UiConfig Current { get; private set; } = Load();

    private static UiConfig Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                string json = File.ReadAllText(ConfigPath);
                return JsonSerializer.Deserialize<UiConfig>(json) ?? new UiConfig();
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"[RewardPredictorMod] 設定ファイルの読み込みに失敗しました: {ex.Message}");
        }
        return new UiConfig();
    }

    public static void Save(
        Vector2? buttonPos = null,
        bool? autoPopup = null,
        bool? uiLocked = null,
        bool? showButtonBar = null,
        float? modalScale = null,
        float? modalOpacity = null)
    {
        try
        {
            if (buttonPos.HasValue)
            {
                Current.ButtonX = buttonPos.Value.X;
                Current.ButtonY = buttonPos.Value.Y;
            }
            if (autoPopup.HasValue)
            {
                Current.AutoPopupEnabled = autoPopup.Value;
            }
            if (uiLocked.HasValue)
            {
                Current.UiLocked = uiLocked.Value;
            }
            if (showButtonBar.HasValue)
            {
                Current.ShowButtonBar = showButtonBar.Value;
            }
            if (modalScale.HasValue)
            {
                Current.ModalScale = modalScale.Value;
            }
            if (modalOpacity.HasValue)
            {
                Current.ModalOpacity = modalOpacity.Value;
            }

            string json = JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(ConfigPath, json);
        }
        catch (Exception ex)
        {
            Log.Warn($"[RewardPredictorMod] 設定ファイルの保存に失敗しました: {ex.Message}");
        }
    }
}