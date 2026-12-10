using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Godot;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;

namespace RewardPredictorMod;

public static class UiFormatHelper
{
    private static readonly Regex EnergyImgClusterRegex = new(
        @"(?:\[img[^\]]*\][^\[]*energy_icon[^\[]*\[/img\]\s*)+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SingleEnergyImgRegex = new(
        @"\[img[^\]]*\][^\[]*energy_icon[^\[]*\[/img\]",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex RawEnergyPathClusterRegex = new(
        @"(?:res://\S*energy_icon\S*\s*)+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SingleRawEnergyPathRegex = new(
        @"res://\S*energy_icon\S*",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex StarImgRegex = new(
        @"\[img[^\]]*\][^\[]*star_icon[^\[]*\[/img\]",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex RawStarPathRegex = new(
        @"res://\S*star_icon\S*",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex AnyImgTagRegex = new(
        @"\[img[^\]]*\][^\[]*\[/img\]",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex AnyResPathRegex = new(
        @"res://\S+\.(?:png|tres|svg)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex GenericBbCodeRegex = new(
        @"\[/?[a-zA-Z0-9_=#]+\]",
        RegexOptions.Compiled);

    private static readonly Dictionary<string, Texture2D?> RelicTextureCache = new(StringComparer.Ordinal);

    /// <summary>
    /// ゲーム内のローカライズ文字列から BBCode / 画像タグを安全に整形し、
    /// energy_icon / star_icon の生パス露出を防いで読みやすいプレーンテキストへ変換する。
    /// </summary>
    public static string CleanRichText(string? input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;

        // 1. [img]...energy_icon...[/img] を「⚡エナジー」（連続時は「⚡エナジー×N」）へ変換
        string text = EnergyImgClusterRegex.Replace(input, m =>
        {
            int count = SingleEnergyImgRegex.Matches(m.Value).Count;
            return count > 1 ? $"⚡エナジー×{count}" : "⚡エナジー";
        });

        // 2. [img]...star_icon...[/img] を「★スター」へ変換
        text = StarImgRegex.Replace(text, "★スター");

        // 3. その他の [img]...[/img] タグはパスごと除去（res://... の露出防止）
        text = AnyImgTagRegex.Replace(text, string.Empty);

        // 4. 通常の BBCode タグ除去
        string stripped;
        try
        {
            stripped = StringHelper.StripBbCode(text);
        }
        catch
        {
            stripped = GenericBbCodeRegex.Replace(text, string.Empty);
        }

        // 5. 万一すでに [img] だけ剥がされて残った生パス（res://.../energy_icon.png 等）も救済
        stripped = RawEnergyPathClusterRegex.Replace(stripped, m =>
        {
            int count = SingleRawEnergyPathRegex.Matches(m.Value).Count;
            return count > 1 ? $"⚡エナジー×{count}" : "⚡エナジー";
        });
        stripped = RawStarPathRegex.Replace(stripped, "★スター");
        stripped = AnyResPathRegex.Replace(stripped, string.Empty);

        return Regex.Replace(stripped, @"\s+", " ").Trim();
    }

    /// <summary>
    /// Godot 4 RichTextLabel (BbcodeEnabled=true) 向けにプレーンテキスト内の '[' を安全にエスケープする。
    /// </summary>
    public static string EscapeBbCode(string? plainText)
    {
        if (string.IsNullOrEmpty(plainText)) return string.Empty;
        return plainText.Replace("[", "[lb]");
    }

    /// <summary>
    /// RichTextLabel 用のレリック画像パスを解決する（存在確認済みのみ返す）。
    /// </summary>
    public static string? ResolveRelicIconPath(RelicModel? relic)
    {
        if (relic == null) return null;

        try
        {
            string iconPath = relic.IconPath;
            if (!string.IsNullOrWhiteSpace(iconPath) && ResourceLoader.Exists(iconPath))
            {
                return iconPath;
            }
        }
        catch { }

        try
        {
            string entry = relic.Id.Entry.ToLowerInvariant();
            string bigPath = ImageHelper.GetImagePath($"relics/{entry}.png");
            if (!string.IsNullOrWhiteSpace(bigPath) && ResourceLoader.Exists(bigPath))
            {
                return bigPath;
            }
        }
        catch { }

        return null;
    }

    /// <summary>
    /// RichTextLabel 用のポーション画像パスを解決する（存在確認済みのみ返す）。
    /// </summary>
    public static string? ResolvePotionIconPath(PotionModel? potion)
    {
        if (potion == null) return null;

        try
        {
            string imagePath = potion.ImagePath;
            if (!string.IsNullOrWhiteSpace(imagePath) && ResourceLoader.Exists(imagePath))
            {
                return imagePath;
            }
        }
        catch { }

        return null;
    }

    /// <summary>
    /// Button.Icon 等に使うレリック Texture2D を安全に読み込む（破棄済みキャッシュ対策付き）。
    /// </summary>
    public static Texture2D? LoadRelicTextureSafe(RelicModel? relic)
    {
        if (relic == null) return null;

        string? path = ResolveRelicIconPath(relic);
        if (!string.IsNullOrWhiteSpace(path))
        {
            if (RelicTextureCache.TryGetValue(path, out Texture2D? cached))
            {
                if (cached != null && GodotObject.IsInstanceValid(cached))
                {
                    return cached;
                }
                RelicTextureCache.Remove(path);
            }

            try
            {
                Texture2D? loaded = ResourceLoader.Load<Texture2D>(path, null, ResourceLoader.CacheMode.Reuse);
                if (loaded != null && GodotObject.IsInstanceValid(loaded))
                {
                    RelicTextureCache[path] = loaded;
                    return loaded;
                }
            }
            catch { }
        }

        try
        {
            Texture2D? direct = relic.Icon;
            if (direct != null && GodotObject.IsInstanceValid(direct))
            {
                return direct;
            }
        }
        catch { }

        return null;
    }

    /// <summary>
    /// レリックのプレーン名称を取得する。
    /// </summary>
    public static string GetRelicPlainName(RelicModel? relic, string? fallback = null)
    {
        if (relic == null) return fallback ?? "不明なレリック";
        try
        {
            string title = CleanRichText(relic.Title.GetFormattedText());
            return !string.IsNullOrWhiteSpace(title) ? title : (fallback ?? relic.Id.Entry);
        }
        catch
        {
            return fallback ?? relic.Id.Entry;
        }
    }

    /// <summary>
    /// ポーションのプレーン名称を取得する。
    /// </summary>
    public static string GetPotionPlainName(PotionModel? potion, string? fallback = null)
    {
        if (potion == null) return fallback ?? "不明なポーション";
        try
        {
            string title = CleanRichText(potion.Title.GetFormattedText());
            return !string.IsNullOrWhiteSpace(title) ? title : (fallback ?? potion.Id.Entry);
        }
        catch
        {
            return fallback ?? potion.Id.Entry;
        }
    }

    /// <summary>
    /// RichTextLabel (BbcodeEnabled=true) 用の「[img] レリック名」BBCode を生成する。
    /// </summary>
    public static string FormatRelicBbCode(RelicModel? relic, string? fallbackName = null, int iconSize = 22)
    {
        string name = GetRelicPlainName(relic, fallbackName);
        string escapedName = EscapeBbCode(name);
        string? iconPath = ResolveRelicIconPath(relic);
        if (!string.IsNullOrWhiteSpace(iconPath))
        {
            return $"[img={iconSize}x{iconSize}]{iconPath}[/img] {escapedName}";
        }
        return escapedName;
    }

    /// <summary>
    /// RichTextLabel (BbcodeEnabled=true) 用の「[img] 任意ラベル」BBCode を生成する（おもちゃ箱の「おもちゃの○○」表記等）。
    /// </summary>
    public static string FormatRelicBbCodeWithLabel(RelicModel? relic, string label, int iconSize = 22)
    {
        string escapedLabel = EscapeBbCode(label);
        string? iconPath = ResolveRelicIconPath(relic);
        if (!string.IsNullOrWhiteSpace(iconPath))
        {
            return $"[img={iconSize}x{iconSize}]{iconPath}[/img] {escapedLabel}";
        }
        return escapedLabel;
    }

    /// <summary>
    /// RichTextLabel (BbcodeEnabled=true) 用の「[img] ポーション名」BBCode を生成する。
    /// </summary>
    public static string FormatPotionBbCode(PotionModel? potion, string? fallbackName = null, int iconSize = 20)
    {
        string name = GetPotionPlainName(potion, fallbackName);
        string escapedName = EscapeBbCode(name);
        string? iconPath = ResolvePotionIconPath(potion);
        if (!string.IsNullOrWhiteSpace(iconPath))
        {
            return $"[img={iconSize}x{iconSize}]{iconPath}[/img] {escapedName}";
        }
        return escapedName;
    }
}
