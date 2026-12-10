# AGENTS.md — RewardPredictorMod 開発ガイドライン

本ドキュメントは、Slay the Spire 2 向け C# / Godot / Harmony Mod「RewardPredictorMod」の開発を引き継ぐ AI エージェント向けの共通ルールおよび作業基準です。重複や漏れを防ぐため、すべての作業において以下のルールを厳守してください。

---

## 1. コミュニケーション・出力フォーマットのルール

* **使用言語:** すべての返答・解説・報告は**日本語**で行うこと。
* **コード出力形式:** コードの修正や新規作成を提示する際は、**ファイルごとに独立したコードブロック**を作成すること（複数ファイルを1つのコードブロックにまとめない）。
* **全文出力の原則:** コード提示時は差分のみの抜粋ではなく、原則として省略せず**ファイル全文**を出力すること。

---

## 2. 参照アセンブリ・逆コンパイル資産の運用ルール

* **参照DLLの場所:** ゲーム本体の参照アセンブリ（`StS2.dll` 等）は `/game_refs/dll` 配下にある。
* **過去の調査履歴:** 過去に参照したゲーム本体コードの記録や仕様メモは `/game_refs/sts2_code_reference.md` に記載されているため、コード調査時はまずこのファイルを確認すること。
* **逆コンパイル済みコードの場所:** 逆コンパイルされたコードは `/game_refs/decompiled` 配下に格納されている。
* **逆コンパイル資産の蓄積報告:** 逆コンパイル処理には時間がかかるため、作業中に**複数回参照したクラス・メソッド**がある場合は作業終了時に報告し、`/game_refs/decompiled` 配下に逆コンパイル済みコードを用意してもらうよう整理・案内すること。

---

## 3. ビルドと作業完了の基準

* **ビルドコマンド:**
  ```bash
  dotnet build -c Release
  ```
* **完了条件:** コードの更新は、必ず `dotnet build -c Release` を実行し、**コンパイルエラー 0 件でビルドが通る状態**まで完了させること（実機起動やゲーム内挙動のテストが必要な場合は、その旨と確認手順を明記して引き継ぐこと）。

---

## 4. 技術上の注意点・過去の落とし穴

### 4.1 ゲーム本体 API・Harmony パッチの安全性
* **推測による実装の禁止:** ゲーム本体（`MegaCrit.Sts2.Core.*`）や Godot のクラス名・プロパティ・メソッドシグネチャを推測で記述しないこと。必ず `/game_refs/sts2_code_reference.md`、`/game_refs/decompiled`、および `/game_refs/dll` の参照アセンブリで実在と正確な型・引数を検証してから実装すること。
* **シグネチャの厳密一致:** 存在しないメンバーへのアクセスや、引数型・パラメータ名が一致しない Harmony パッチは、ビルド失敗や実行時の `HarmonyException`（パッチ適用の中断）を引き起こす。パッチの追加・修正時は対象メソッドの定義を厳密に一致させること。

### 4.2 Godot UI・ホットキー・状態同期の実装ルール
* **ホットキー監視はポーリング方式を維持:** Godot のイベント駆動入力（`_UnhandledInput` 等）は他の Mod やゲーム内 UI にイベントを消費され反応しなくなることがあるため、グローバルなホットキー検知にはフレーム単位のポーリング方式を採用・維持すること。
* **Godot ノードの生存確認:** `CanvasLayer` や `Control` などの UI ノードを操作・更新する際は、必ず `GodotObject.IsInstanceValid(...)` でインスタンスの有効性を確認し、破棄済みオブジェクトへのアクセスエラーを防ぐこと。
* **状態同期とプレイヤー判定:** 新規ラン開始、セーブデータロード、マルチプレイ、イベント／宝箱／報酬／カード選択などの画面遷移時に、`PredictionManager` や `PredictionState` の予測状態・マップルートが欠落したり、不要なリセットが起きたりしないようローカルプレイヤー判定と更新タイミングに注意すること。

---

## 5. 作業終了時の報告テンプレート

作業を終える際は、以下の 4 項目を必ず報告に含めること。

1. **変更・追加したファイルの一覧と概要**
2. **`dotnet build -c Release` の実行結果**（エラー 0 件であることの確認）
3. **複数回参照したコードの一覧**（`/game_refs/decompiled` 配下に逆コンパイル済みコードを用意してほしいクラス・メソッド対象）
4. **`/game_refs/sts2_code_reference.md` に追記すべき調査メモ**（新たに判明した仕様・未確認事項・注意点）

---

## 6. UIデザインガイドライン（案B: Cool Glassmorphism）

本 Mod の UI は、Google Labs 系のデザイン原則から本プロジェクト（Godot 4 / C# デスクトップゲームオーバーレイ）に実用性・互換性の高い以下の 3 手法を厳選して採用している。

### 6.1 採用リソースと役割
1. **`DESIGN.md`（Google Labs 形式の統一デザイン仕様書）**
   - リポジトリ直下の [`DESIGN.md`](DESIGN.md) に、カラー・タイポグラフィ・角丸・エレベーション・レイアウト原則・コンポーネント規約を単一ソース（Single Source of Truth）として集約している。
   - UI を新規追加・改修する際は、必ず `DESIGN.md` を確認してから実装すること。
2. **`Atmospheric Glass`（Godot 4 翻訳版・案B: Cool Glassmorphism）**
   - 深い濃紺の半透明ガラス面（`BgCanvas` / `BgSurface`）、極細 1px のシアン／アイスブルー発光縁（`BorderAccent` / `BorderAccentSoft` / `BorderSubtle`）、ソフトドロップシャドウ（`ShadowSize` + `ShadowOffset`）で、ゲーム本体の暖色演出と干渉しない落ち着いたツール感のあるガラス質感を `StyleBoxFlat` のみで軽量に表現する。
   - ※ゴールド（`#FFD700`）はゲーム内ゴールド金額表記専用とし、UI 枠や見出しの装飾には使わない。
3. **`enhance-prompt`（実装前デザインチェックリスト原則）**
   - 新規画面・コンポーネント実装前に、①情報階層の整理（プライマリ／セカンダリ／危険操作の明確化）、②余白（4px / 6px / 10px / 14px グリッド）と区切り線、③ボタン4状態（normal / hover / pressed / disabled）とフォーカス視認性、④ゲーム背景上でのコントラスト確保、⑤絵文字依存を避けてゲーム内実アセット（カード・レリック・ポーション・敵ポートレート・イベント絵・部屋アイコン）を優先すること、を点検する。

### 6.2 実装ルール（`UiTheme.cs` の利用）
* **デザイントークンの一元利用:** 色・角丸・ボーダー・ボタン／入力欄／カードパネルのスタイルはすべて [`src/UI/Theme/UiTheme.cs`](src/UI/Theme/UiTheme.cs) に定義されている。個別の画面コードに `new StyleBoxFlat` や `new Color(...)` を散在させず、原則として `UiTheme` のファクトリ・適用ヘルパーを使用すること。
  * パネル: `UiTheme.CreateModalPanelStyle(...)`, `UiTheme.CreateSubPanelStyle()`, `UiTheme.CreateFloatingCardStyle()`, `UiTheme.CreateDrawerStyle()`, `UiTheme.CreateSectionCard(...)`
  * ボタン: `UiTheme.ApplyButtonStyle(...)`, `UiTheme.ApplyPrimaryButtonStyle(...)`, `UiTheme.ApplyDangerButtonStyle(...)`, `UiTheme.ApplyGhostButtonStyle(...)`, `UiTheme.ApplyTabButtonStyle(...)`
  * フォーム要素: `UiTheme.ApplyLineEditStyle(...)`, `UiTheme.ApplyOptionButtonStyle(...)`, `UiTheme.ApplyCheckBoxStyle(...)`, `UiTheme.CreateHairlineSeparator()`
* **レイアウト安全性（横幅無限拡大防止）:** ウィンドウ外枠は `PanelContainer` ではなく固定サイズの `Panel`（`ClipContents = true`）を使い、`ScrollContainer` には `HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled` を指定する。
* **ゲーム内画像の積極活用:** 敵やイベントなど一覧性の高い画面では絵文字や記号の代わりに [`src/Core/Utils/EnemyEventImageProvider.cs`](src/Core/Utils/EnemyEventImageProvider.cs)（`NCreatureVisuals` + `SubViewport` / `res://images/events/{entry}.png`）や `RelicModel.Icon`・`PotionModel.Image`・`NCard.Create` を用いる。
* **デバッグ・コンソール系 UI:** 絵文字は使用せず、実際のコマンド名（`travel`, `win_combat`, `godmode`, `heal999` 等）をそのまま表記する。選択肢の多いカタログ操作はランチャーと分離した大型モーダルブラウザで提供する。

---

## 7. AI エージェント開発チーム運用ガイドライン（Gemini 4 Neon / Antigravity ワークフロー）

今後の機能開発・改修・デバッグでは、Gemini 4 Neon および Antigravity の運用原則に従い、以下のルールで計画・分業・検証・引き継ぎを行うこと。

### 7.1 ドキュメントと知識の役割分離
* **`AGENTS.md`（常駐ルール）:** 永続的なプロジェクト規約・所有権ルール・完了基準のみを**簡潔に**保つ（古い過剰なガードレールや個別タスクの細則で肥大化させない）。
* **`BUILD.md`（タスク契約書）:** 中〜大規模な機能追加や複数ファイル改修では、実装前に計画・データ構造・共有インターフェース・ファイル所有権・受入条件（Acceptance Cases）・検証コマンドを `BUILD.md` に明記し、ユーザー確認を経てから実装に入る。
* **`HANDOFF.md`（セッション引き継ぎ書）:** フェーズ切替時・作業区切り・`/compact` 実行前には、①合意済みゴールと現在状態、②関連ファイルと起動／確認手順、③共有インターフェースと重要判断の理由、④実行済みチェック・結果・証跡パス、⑤既知のギャップと次の未完了タスク、を簡潔に `HANDOFF.md` へ記録する。
* **専門手順のスキル化（`.agents/skills/<name>/SKILL.md`）:** リリース前点検などの定型検証手順は `AGENTS.md` に長文化せず、独立したスキルとして管理する。

### 7.2 役割分担と並列実装の規律（Orchestrator / `/swarm`）
* **計画と実行の分離:** 計画・アーキテクチャ設計・レビュー（Planner 役：Neon 等）と、検索・編集・ビルド・テスト（Executor 役：Hydrogen 等）の責務を明確に分ける。思考の深さを上げる前に、まず不足情報や失敗しているチェックを特定する。
* **所有権と共有契約の先決め:** 並列編集を行う前に、ファイル所有権・エクスポートする関数／型・UI ID・データ形式を Coordinator が確定する。共有エントリポイントは単一オーナー制とし、契約変更が必要な場合は他ワーカーが依存する前に Coordinator へエスカレーションする。
* **独立タスクのみ並列化:** ワーカーを増やすのは明確なオーナーとテスト可能な成果物を持てる独立作業がある時だけとし、密結合な変更は順序を決めて直列で進める。
* **承認ゲート:** 有料 API／外部サービスの追加、公開、リモートへの Git push、課金が発生する外部ツール実行（事前 `--dry-run` 確認を推奨）は、必ず実行前にユーザーの承認を得る。

### 7.3 検証・不具合報告・修正サイクルの基準
* **証跡ベース＆正直な完了報告:** すべての完了項目は実際のコマンド・出力・成果物パスに紐づけて報告する。失敗したチェック、環境都合でブロックされた検証、未テストの範囲は隠さず明示する。
* **不具合報告の標準形式（Verifier 運用）:** 不具合は **Case（再現手順）／Expected（期待挙動）／Observed（実測挙動）／Evidence（ログ・画像・パス）／Owner（担当）** をセットで記録する。
* **修正後の回帰確認:** 不具合修正時は既存のデータ形式や無関係な挙動を壊さず、対象バグ向けの確認手段を追加・更新した上で、影響する検証シーケンスを再実行してから完了とする。

### 7.4 スラッシュコマンド・セッション運用の習慣
* **仕様整理:** 曖昧な要件は `/plan` や `/grill-me` で実装前に詰め、受入条件を確定する。
* **並列実行・難関調査:** 分業は `/swarm`（ボード確認は `/swarm board`）、UI 検査は `/browser`、難関バグは `/boost`、複数マイルストーンは `/teamwork` を適材適所で使い分ける。
* **コンテキスト衛生:** 作業中の脇道質問は `/btw` を使い、`/compact` の前には必ず `HANDOFF.md` を更新してデータ形式・所有権・証跡パス・未解決事項が失われないようにする。
* **学習の定着:** `/learn` でルール・スキルを追加する際は、直前タスク固有の前提が紛れ込んでいないか精査してから恒久ルール化する。