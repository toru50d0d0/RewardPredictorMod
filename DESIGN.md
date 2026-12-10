---
name: RewardPredictorMod — Cool Glassmorphism Design System (Proposal B)
version: 2.0.0
platform: Godot 4 (.NET 9 / C# Harmony Mod for Slay the Spire 2)
theme_lineage:
  - Google Labs DESIGN.md Specification (8 Canonical Sections)
  - Atmospheric Glass (Deep Navy Translucent Surfaces + Ice-Blue / Cyan Luminous Hairline Borders + Layered Depth)
tokens:
  colors:
    bg_canvas: "#070B14F2"
    bg_surface: "#0D1525E0"
    bg_surface_elevated: "#121D32F0"
    bg_surface_interactive: "#16243BE6"
    bg_surface_hover: "#1F3252F5"
    bg_surface_pressed: "#0D1728FA"
    bg_surface_active: "#132B47F2"
    border_subtle: "#334A6E7A"
    border_strong: "#587AAAB8"
    border_accent: "#5BC8F5CC"
    border_accent_soft: "#4CA8D875"
    border_danger: "#E06C7AE0"
    accent_primary: "#7AD8F8"
    accent_muted: "#60A8CC"
    semantic_gold: "#FFD700"
    semantic_success: "#74E0AF"
    semantic_warning: "#F0C36B"
    semantic_danger: "#F0747D"
    text_primary: "#ECF3FF"
    text_secondary: "#B8C8DF"
    text_muted: "#7B8FA9"
    text_disabled: "#5A6B84"
  typography:
    title_lg: 18
    title_md: 16
    title_sm: 15
    body_md: 14
    body_sm: 13
    caption: 12
    micro: 11
  spacing:
    xs: 4
    sm: 6
    md: 10
    lg: 14
    xl: 18
  radii:
    sm: 5
    md: 8
    lg: 12
  elevation:
    modal_shadow_size: 18
    overlay_shadow_size: 12
    card_shadow_size: 6
    shadow_color: "#02050CA3"
---

# RewardPredictorMod — DESIGN.md

## Overview

RewardPredictorMod の UI は、**Atmospheric Glass（半透明の深い濃紺ガラス＋繊細なシアン／アイスブルーの 1px 発光縁＋明確な階層シャドウ）** をベースとした「**クール・グラスモーフィズム（案B: Cool Glassmorphism）**」を採用する。

Slay the Spire 2 本体の暖色系エフェクトやゴールド演出と干渉しないよう、オーバーレイ UI 自体の主張を抑えた落ち着いた濃紺＋アイスブルー基調とし、長時間の閲覧でも目が疲れずツールとして自然に機能する情報階層を最優先する。すべての色・角丸・余白・影・ボタン状態は `src/UI/Theme/UiTheme.cs` のトークン経由で一元管理する。

## Colors

| トークン名 | Hex / RGBA | 役割 |
|---|---|---|
| `bg_canvas` | `#070B14` (alpha 0.95) | モーダルウィンドウ・大型ブラウザの最背面濃紺ガラス面 |
| `bg_surface` | `#0D1525` (alpha 0.88) | サブパネル・カラム枠（左マップ枠／中央予測枠／右キュー枠） |
| `bg_surface_elevated` | `#121D32` (alpha 0.94) | 浮動オーバーレイ（次戦カード報酬・トースト・確認ダイアログ） |
| `bg_surface_interactive` | `#16243B` (alpha 0.90) | 通常ボタン・入力欄・ドロップダウンのベース面 |
| `bg_surface_hover` | `#1F3252` (alpha 0.96) | ボタン／タイルのホバー時ハイライト面 |
| `bg_surface_active` | `#132B47` (alpha 0.95) | 選択中タブ・選択中エンシェント・現在 Act のクールアクティブ面 |
| `border_subtle` | `#334A6E` (alpha 0.48) | 通常セクション枠・ボタン通常枠の繊細な 1px ヘアライン |
| `border_accent` | `#5BC8F5` (alpha 0.80) | モーダル外枠・選択中タブ・フォーカス時のアイスシアン発光縁 |
| `border_accent_soft` | `#4CA8D8` (alpha 0.46) | ドロワー外枠・ホバー枠・プライマリボタン通常時の控えめな青縁 |
| `border_danger` | `#E06C7A` (alpha 0.88) | 削除・破壊的操作ボタンのアクセント枠 |
| `text_primary` | `#ECF3FF` | メイン本文・カード名・見出し（冷涼感のあるソフトホワイト） |
| `text_secondary` | `#B8C8DF` | 補助ラベル・キュー内サブ項目 |
| `text_muted` | `#7B8FA9` | ヒント・注釈・通過済項目 |
| `accent_primary` | `#7AD8F8` | セクション見出し・アクティブタブ文字・強調数値 |
| `semantic_gold` | `#FFD700` | ゲーム内のゴールド金額表記専用（UI 装飾には使わない） |
| `semantic_success` | `#74E0AF` | ポーション確定・成功ステータス・出現可イベント |
| `semantic_danger` | `#F0747D` | セール強調・資金不足・失敗ステータス・削除警告 |

## Typography

* **サイズ階層（Godot `font_size` / `normal_font_size`）:**
  * `title_lg (18px)`：タブ大見出し・ダイアログタイトル
  * `title_md (16px)`：パネルヘッダー・右枠キュー大見出し
  * `title_sm (15px)`：メインタブボタン・常時ボタンバー・中央予測本文
  * `body_md (14px)`：セクション見出し・設定項目・一般リスト本文
  * `body_sm (13px)`：キュー詳細・プルダウンボタン・補助操作ボタン
  * `caption (12px)`：ヒント文・ステータスバー・コンパクトコマンドボタン
  * `micro (11px)`：アイコンバッジ・件数カウント

## Layout

* **余白スケール:** `xs = 4px`, `sm = 6px`, `md = 10px`, `lg = 14px`, `xl = 18px` の 5 段階に統一する。
* **モーダル外枠制約:** ルートには `PanelContainer` を使わず固定サイズ `Panel`（`ClipContents = true`）＋内包 `VBoxContainer`（`LayoutPreset.FullRect`）を採用し、解像度に応じてクランプすることで閉じるボタンが画面外へ出ないようにする。
* **スクロールコンテナ制約:** 縦スクロール枠は必ず `HorizontalScrollMode = Disabled` を指定し、本文には `RichTextLabel`（`FitContent = true`, `ScrollActive = false`, `CustomMinimumSize = (10, 0)`）を使って Godot 4 の横幅無限拡大ループを防ぐ。

## Elevation & Depth

* **3 段階のレイヤー深度（Atmospheric Glass の再現）:**
  1. **Base Modal / Drawer (`Elevation 3`)**: `BgColor = bg_canvas`, `Border = 1px border_accent / border_accent_soft`, `ShadowSize = 18`, `ShadowOffset = (0, 6)`
  2. **Floating Overlay / Dialog (`Elevation 2`)**: `BgColor = bg_surface_elevated`, `Border = 1px border_accent_soft`, `ShadowSize = 12`, `ShadowOffset = (0, 4)`
  3. **Inner Section Panel / Card Tile (`Elevation 1`)**: `BgColor = bg_surface`, `Border = 1px border_subtle`, `ShadowSize = 0`

## Shapes

* **角丸トークン:** `sm = 5px`, `md = 8px`, `lg = 12px`
* ボーダー幅は全要素 `1px` の極細ヘアラインを基本とし、野暮ったい太枠や派手な金縁を避ける。

## Components

すべての標準 UI パーツは `UiTheme` ヘルパー経由でスタイルを適用する。

* **Modal / Panel:** `UiTheme.CreateModalPanelStyle()`, `UiTheme.CreateSubPanelStyle()`, `UiTheme.CreateElevatedOverlayStyle()`, `UiTheme.CreateDrawerStyle()`, `UiTheme.CreateSectionCard()`
* **Buttons:** `UiTheme.ApplyButtonStyle()`, `UiTheme.ApplyTabButtonStyle()`, `UiTheme.ApplyPrimaryButtonStyle()`, `UiTheme.ApplyDangerButtonStyle()`, `UiTheme.ApplyGhostButtonStyle()`
* **Inputs / Selects:** `UiTheme.ApplyLineEditStyle()`, `UiTheme.ApplyOptionButtonStyle()`, `UiTheme.ApplyCheckBoxStyle()`, `UiTheme.CreateHairlineSeparator()`

## Do's and Don'ts

* **Do:**
  * 新規パネル・ボタン・入力欄を追加するときは必ず `UiTheme` のメソッド・カラー定数を使う。
  * 実ゲームアセット（カード・レリック・ポーション・敵ポートレート・イベント絵・部屋アイコン）を優先して表示する。
  * ゲーム内のゴールド金額のみ `SemanticGold (#FFD700)` を使い、UI 枠や見出しはシアン／アイスブルーで統一する。
* **Don't:**
  * 各タブ・各ファイルにバラバラな RGB 値や `StyleBoxFlat` を直書きしない。
  * UI 枠・見出しに派手なゴールド縁を使わない（背景と干渉するため）。
  * `PanelContainer` 直下に `ScrollContainer`＋`AutowrapMode` の `Label` を置かない。
