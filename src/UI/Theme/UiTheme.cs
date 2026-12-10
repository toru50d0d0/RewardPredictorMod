using Godot;

namespace RewardPredictorMod;

/// <summary>
/// DESIGN.md（案B: Cool Glassmorphism — 濃紺ガラス × シアン／アイスブルー発光縁）と
/// 1 対 1 対応する Godot 4 共通デザイントークンおよび StyleBoxFlat / コントロールスタイリング基盤。
/// </summary>
public static class UiTheme
{
    // --- Palette Tokens (Proposal B: Cool Glassmorphism) ---
    public static readonly Color BgCanvas = new(0.027f, 0.043f, 0.078f, 0.95f);           // #070B14F2 (Deep Navy Glass)
    public static readonly Color BgSurface = new(0.051f, 0.082f, 0.145f, 0.88f);          // #0D1525E0
    public static readonly Color BgSurfaceElevated = new(0.071f, 0.114f, 0.196f, 0.94f);  // #121D32F0
    public static readonly Color BgInteractive = new(0.086f, 0.141f, 0.231f, 0.90f);      // #16243BE6
    public static readonly Color BgHover = new(0.122f, 0.196f, 0.322f, 0.96f);            // #1F3252F5
    public static readonly Color BgPressed = new(0.051f, 0.090f, 0.157f, 0.98f);          // #0D1728FA
    public static readonly Color BgDisabled = new(0.063f, 0.082f, 0.118f, 0.55f);
    public static readonly Color BgActive = new(0.075f, 0.169f, 0.278f, 0.95f);           // #132B47F2 (Cool Ice Active)
    public static readonly Color BgActiveHover = new(0.098f, 0.227f, 0.369f, 0.98f);      // #193A5EF8
    public static readonly Color BgDanger = new(0.212f, 0.082f, 0.110f, 0.92f);
    public static readonly Color BgDangerHover = new(0.282f, 0.110f, 0.141f, 0.96f);
    public static readonly Color BgInput = new(0.043f, 0.067f, 0.118f, 0.94f);

    public static readonly Color BorderSubtle = new(0.200f, 0.290f, 0.431f, 0.48f);       // #334A6E7A
    public static readonly Color BorderStrong = new(0.345f, 0.478f, 0.667f, 0.72f);       // #587AAAB8
    public static readonly Color BorderAccent = new(0.357f, 0.784f, 0.961f, 0.80f);       // #5BC8F5CC (Ice Cyan Glow)
    public static readonly Color BorderAccentSoft = new(0.298f, 0.659f, 0.847f, 0.46f);   // #4CA8D875
    public static readonly Color BorderDanger = new(0.878f, 0.424f, 0.478f, 0.88f);
    public static readonly Color BorderCyan = BorderAccent;

    // 互換エイリアス（既存参照も自然にクール・アイス調へ統一）
    public static readonly Color BorderGold = BorderAccent;
    public static readonly Color BorderGoldSoft = BorderAccentSoft;

    public static readonly Color AccentPrimary = new(0.478f, 0.847f, 0.973f, 1.0f);       // #7AD8F8 (Ice Cyan)
    public static readonly Color AccentMuted = new(0.376f, 0.659f, 0.800f, 1.0f);         // #60A8CC
    public static readonly Color AccentCyan = AccentPrimary;
    public static readonly Color AccentGold = AccentPrimary;
    public static readonly Color AccentGoldMuted = AccentMuted;

    public static readonly Color SemanticGold = new(1.000f, 0.843f, 0.000f, 1.0f);        // #FFD700 (ゲーム内ゴールド数値専用)
    public static readonly Color SemanticSuccess = new(0.455f, 0.878f, 0.686f, 1.0f);     // #74E0AF
    public static readonly Color SemanticWarning = new(0.941f, 0.765f, 0.420f, 1.0f);     // #F0C36B
    public static readonly Color SemanticDanger = new(0.941f, 0.455f, 0.490f, 1.0f);      // #F0747D

    public static readonly Color TextPrimary = new(0.925f, 0.953f, 1.000f, 1.0f);         // #ECF3FF (Cool Ice White)
    public static readonly Color TextSecondary = new(0.722f, 0.784f, 0.875f, 1.0f);       // #B8C8DF
    public static readonly Color TextMuted = new(0.482f, 0.561f, 0.663f, 1.0f);           // #7B8FA9
    public static readonly Color TextDisabled = new(0.353f, 0.420f, 0.518f, 1.0f);

    public static readonly Color ShadowColor = new(0.008f, 0.020f, 0.047f, 0.64f);

    // --- Typography Tokens ---
    public const int FontTitleLg = 18;
    public const int FontTitleMd = 16;
    public const int FontTitleSm = 15;
    public const int FontBodyMd = 14;
    public const int FontBodySm = 13;
    public const int FontCaption = 12;
    public const int FontMicro = 11;

    // --- Radius Tokens ---
    public const int RadiusSm = 5;
    public const int RadiusMd = 8;
    public const int RadiusLg = 12;

    // --- Surface StyleBox Factories ---

    public static StyleBoxFlat CreateModalPanelStyle(float? alphaOverride = null)
    {
        float alpha = alphaOverride ?? ConfigManager.Current.ModalOpacity;
        return new StyleBoxFlat
        {
            BgColor = new Color(BgCanvas.R, BgCanvas.G, BgCanvas.B, alpha),
            BorderColor = BorderAccent,
            BorderWidthLeft = 1,
            BorderWidthTop = 1,
            BorderWidthRight = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = RadiusLg,
            CornerRadiusTopRight = RadiusLg,
            CornerRadiusBottomLeft = RadiusLg,
            CornerRadiusBottomRight = RadiusLg,
            ShadowColor = ShadowColor,
            ShadowSize = 18,
            ShadowOffset = new Vector2(0, 6),
            ContentMarginLeft = 14,
            ContentMarginRight = 14,
            ContentMarginTop = 12,
            ContentMarginBottom = 12
        };
    }

    public static StyleBoxFlat CreateSubPanelStyle(int padH = 10, int padV = 10)
    {
        return new StyleBoxFlat
        {
            BgColor = BgSurface,
            BorderColor = BorderSubtle,
            BorderWidthLeft = 1,
            BorderWidthTop = 1,
            BorderWidthRight = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = RadiusMd,
            CornerRadiusTopRight = RadiusMd,
            CornerRadiusBottomLeft = RadiusMd,
            CornerRadiusBottomRight = RadiusMd,
            ContentMarginLeft = padH,
            ContentMarginRight = padH,
            ContentMarginTop = padV,
            ContentMarginBottom = padV
        };
    }

    public static StyleBoxFlat CreateElevatedOverlayStyle(float alpha = 0.93f, Color? borderColor = null, int padH = 12, int padV = 10)
    {
        return new StyleBoxFlat
        {
            BgColor = new Color(BgSurfaceElevated.R, BgSurfaceElevated.G, BgSurfaceElevated.B, alpha),
            BorderColor = borderColor ?? BorderAccentSoft,
            BorderWidthLeft = 1,
            BorderWidthTop = 1,
            BorderWidthRight = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = RadiusMd,
            CornerRadiusTopRight = RadiusMd,
            CornerRadiusBottomLeft = RadiusMd,
            CornerRadiusBottomRight = RadiusMd,
            ShadowColor = ShadowColor,
            ShadowSize = 12,
            ShadowOffset = new Vector2(0, 4),
            ContentMarginLeft = padH,
            ContentMarginRight = padH,
            ContentMarginTop = padV,
            ContentMarginBottom = padV
        };
    }

    public static StyleBoxFlat CreateDrawerStyle(Color? accentBorder = null)
    {
        return new StyleBoxFlat
        {
            BgColor = BgCanvas,
            BorderColor = accentBorder ?? BorderAccentSoft,
            BorderWidthLeft = 1,
            BorderWidthTop = 1,
            BorderWidthRight = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = RadiusLg,
            CornerRadiusTopRight = RadiusLg,
            CornerRadiusBottomLeft = RadiusLg,
            CornerRadiusBottomRight = RadiusLg,
            ShadowColor = ShadowColor,
            ShadowSize = 16,
            ShadowOffset = new Vector2(0, 5)
        };
    }

    public static StyleBoxFlat CreateButtonBox(
        Color bg,
        Color border,
        int borderWidth = 1,
        int radius = RadiusSm,
        int padH = 10,
        int padV = 5)
    {
        return new StyleBoxFlat
        {
            BgColor = bg,
            BorderColor = border,
            BorderWidthLeft = borderWidth,
            BorderWidthTop = borderWidth,
            BorderWidthRight = borderWidth,
            BorderWidthBottom = borderWidth,
            CornerRadiusTopLeft = radius,
            CornerRadiusTopRight = radius,
            CornerRadiusBottomLeft = radius,
            CornerRadiusBottomRight = radius,
            ContentMarginLeft = padH,
            ContentMarginRight = padH,
            ContentMarginTop = padV,
            ContentMarginBottom = padV
        };
    }

    // --- Control Styling Helpers ---

    public static void ApplyButtonStyle(Button btn, int fontSize = FontBodySm, int padH = 10, int padV = 5)
    {
        btn.AddThemeFontSizeOverride("font_size", fontSize);
        btn.AddThemeColorOverride("font_color", TextPrimary);
        btn.AddThemeColorOverride("font_hover_color", Colors.White);
        btn.AddThemeColorOverride("font_pressed_color", AccentPrimary);
        btn.AddThemeColorOverride("font_disabled_color", TextDisabled);

        btn.AddThemeStyleboxOverride("normal", CreateButtonBox(BgInteractive, BorderSubtle, 1, RadiusSm, padH, padV));
        btn.AddThemeStyleboxOverride("hover", CreateButtonBox(BgHover, BorderAccentSoft, 1, RadiusSm, padH, padV));
        btn.AddThemeStyleboxOverride("pressed", CreateButtonBox(BgPressed, BorderAccent, 1, RadiusSm, padH, padV));
        btn.AddThemeStyleboxOverride("disabled", CreateButtonBox(BgDisabled, BorderSubtle, 1, RadiusSm, padH, padV));
        btn.AddThemeStyleboxOverride("focus", CreateButtonBox(BgHover, BorderAccent, 1, RadiusSm, padH, padV));
    }

    public static void ApplyTabButtonStyle(Button btn, bool isActive, int fontSize = FontBodyMd, int padH = 12, int padV = 6)
    {
        btn.AddThemeFontSizeOverride("font_size", fontSize);
        if (isActive)
        {
            btn.AddThemeColorOverride("font_color", AccentPrimary);
            btn.AddThemeColorOverride("font_hover_color", Colors.White);
            btn.AddThemeColorOverride("font_pressed_color", AccentPrimary);
            btn.AddThemeColorOverride("font_disabled_color", TextDisabled);

            btn.AddThemeStyleboxOverride("normal", CreateButtonBox(BgActive, BorderAccent, 1, RadiusSm, padH, padV));
            btn.AddThemeStyleboxOverride("hover", CreateButtonBox(BgActiveHover, BorderAccent, 1, RadiusSm, padH, padV));
            btn.AddThemeStyleboxOverride("pressed", CreateButtonBox(BgActive, BorderAccent, 1, RadiusSm, padH, padV));
            btn.AddThemeStyleboxOverride("disabled", CreateButtonBox(BgDisabled, BorderSubtle, 1, RadiusSm, padH, padV));
            btn.AddThemeStyleboxOverride("focus", CreateButtonBox(BgActiveHover, BorderAccent, 1, RadiusSm, padH, padV));
        }
        else
        {
            ApplyButtonStyle(btn, fontSize, padH, padV);
        }
    }

    public static void ApplyPrimaryButtonStyle(Button btn, int fontSize = FontBodySm, int padH = 12, int padV = 6)
    {
        btn.AddThemeFontSizeOverride("font_size", fontSize);
        btn.AddThemeColorOverride("font_color", AccentPrimary);
        btn.AddThemeColorOverride("font_hover_color", Colors.White);
        btn.AddThemeColorOverride("font_pressed_color", AccentPrimary);
        btn.AddThemeColorOverride("font_disabled_color", TextDisabled);

        btn.AddThemeStyleboxOverride("normal", CreateButtonBox(BgActive, BorderAccentSoft, 1, RadiusSm, padH, padV));
        btn.AddThemeStyleboxOverride("hover", CreateButtonBox(BgActiveHover, BorderAccent, 1, RadiusSm, padH, padV));
        btn.AddThemeStyleboxOverride("pressed", CreateButtonBox(BgPressed, BorderAccent, 1, RadiusSm, padH, padV));
        btn.AddThemeStyleboxOverride("disabled", CreateButtonBox(BgDisabled, BorderSubtle, 1, RadiusSm, padH, padV));
        btn.AddThemeStyleboxOverride("focus", CreateButtonBox(BgActiveHover, BorderAccent, 1, RadiusSm, padH, padV));
    }

    public static void ApplyDangerButtonStyle(Button btn, int fontSize = FontBodySm, int padH = 10, int padV = 5)
    {
        btn.AddThemeFontSizeOverride("font_size", fontSize);
        btn.AddThemeColorOverride("font_color", new Color(1.0f, 0.85f, 0.87f));
        btn.AddThemeColorOverride("font_hover_color", Colors.White);
        btn.AddThemeColorOverride("font_pressed_color", SemanticDanger);
        btn.AddThemeColorOverride("font_disabled_color", TextDisabled);

        btn.AddThemeStyleboxOverride("normal", CreateButtonBox(BgDanger, BorderDanger, 1, RadiusSm, padH, padV));
        btn.AddThemeStyleboxOverride("hover", CreateButtonBox(BgDangerHover, SemanticDanger, 1, RadiusSm, padH, padV));
        btn.AddThemeStyleboxOverride("pressed", CreateButtonBox(BgPressed, SemanticDanger, 1, RadiusSm, padH, padV));
        btn.AddThemeStyleboxOverride("disabled", CreateButtonBox(BgDisabled, BorderSubtle, 1, RadiusSm, padH, padV));
        btn.AddThemeStyleboxOverride("focus", CreateButtonBox(BgDangerHover, SemanticDanger, 1, RadiusSm, padH, padV));
    }

    public static void ApplyGhostButtonStyle(Button btn, int fontSize = FontBodySm, int padH = 8, int padV = 4)
    {
        btn.AddThemeFontSizeOverride("font_size", fontSize);
        btn.AddThemeColorOverride("font_color", TextSecondary);
        btn.AddThemeColorOverride("font_hover_color", AccentPrimary);
        btn.AddThemeColorOverride("font_pressed_color", TextPrimary);
        btn.AddThemeColorOverride("font_disabled_color", TextDisabled);

        btn.AddThemeStyleboxOverride("normal", CreateButtonBox(new Color(0.08f, 0.13f, 0.21f, 0.65f), BorderSubtle, 1, RadiusSm, padH, padV));
        btn.AddThemeStyleboxOverride("hover", CreateButtonBox(BgHover, BorderAccentSoft, 1, RadiusSm, padH, padV));
        btn.AddThemeStyleboxOverride("pressed", CreateButtonBox(BgPressed, BorderAccent, 1, RadiusSm, padH, padV));
        btn.AddThemeStyleboxOverride("disabled", CreateButtonBox(BgDisabled, BorderSubtle, 1, RadiusSm, padH, padV));
        btn.AddThemeStyleboxOverride("focus", CreateButtonBox(BgHover, BorderAccentSoft, 1, RadiusSm, padH, padV));
    }

    public static void ApplyLineEditStyle(LineEdit edit, int fontSize = FontBodySm)
    {
        edit.AddThemeFontSizeOverride("font_size", fontSize);
        edit.AddThemeColorOverride("font_color", TextPrimary);
        edit.AddThemeColorOverride("font_placeholder_color", TextMuted);
        edit.AddThemeStyleboxOverride("normal", CreateButtonBox(BgInput, BorderSubtle, 1, RadiusSm, 8, 5));
        edit.AddThemeStyleboxOverride("focus", CreateButtonBox(BgInput, BorderAccent, 1, RadiusSm, 8, 5));
    }

    public static void ApplyOptionButtonStyle(OptionButton opt, int fontSize = FontCaption)
    {
        ApplyButtonStyle(opt, fontSize, 8, 4);
    }

    public static void ApplyCheckBoxStyle(CheckBox cb, int fontSize = FontBodyMd)
    {
        cb.AddThemeFontSizeOverride("font_size", fontSize);
        cb.AddThemeColorOverride("font_color", TextPrimary);
        cb.AddThemeColorOverride("font_hover_color", AccentPrimary);
        cb.AddThemeColorOverride("font_pressed_color", AccentPrimary);
        cb.AddThemeColorOverride("font_hover_pressed_color", Colors.White);
    }

    public static PanelContainer CreateSectionCard(string title, Control bodyContent, Color? titleColor = null)
    {
        var card = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ClipContents = true
        };
        card.AddThemeStyleboxOverride("panel", CreateButtonBox(
            new Color(0.063f, 0.098f, 0.165f, 0.80f),
            BorderSubtle,
            1,
            RadiusMd,
            10,
            8));

        var vbox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        vbox.AddThemeConstantOverride("separation", 5);

        var hdr = new Label
        {
            Text = title,
            ClipText = true,
            CustomMinimumSize = new Vector2(10, 0),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        hdr.AddThemeFontSizeOverride("font_size", FontBodySm);
        hdr.AddThemeColorOverride("font_color", titleColor ?? AccentPrimary);
        vbox.AddChild(hdr);
        vbox.AddChild(bodyContent);

        card.AddChild(vbox);
        return card;
    }

    public static HSeparator CreateHairlineSeparator()
    {
        var sep = new HSeparator();
        sep.AddThemeStyleboxOverride("separator", new StyleBoxLine
        {
            Color = BorderSubtle,
            Thickness = 1
        });
        return sep;
    }
}
