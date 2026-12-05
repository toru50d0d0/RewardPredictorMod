# 🎁 RewardPredictorMod - 引継ぎドキュメント

このドキュメントは、『Slay the Spire 2』向けMod「RewardPredictorMod」の開発を引き継ぐ方のための概要および実装履歴です。

---

## 📂 1. プロジェクトのファイル構成

現在の主なファイル構成とそれぞれの役割は以下の通りです。

```text
RewardPredictorMod/
├── RewardPredictorMod.csproj
├── mod_manifest.json
├── events_config.json
├── TRANSFER.md                    # 本引継ぎドキュメント
└── src/
    ├── Core/
    │   ├── Managers/              # 全体の状態や設定を管理するクラス
    │   │   ├── PredictionManager.cs
    │   │   ├── PredictionState.cs
    │   │   ├── ConfigManager.cs
    │   │   └── DreadCheatManager.cs
    │   ├── Simulators/            # 戦闘やイベント、部屋の予測・シミュレーション用
    │   │   ├── CombatSimulator.cs
    │   │   ├── EventQueueSimulator.cs
    │   │   ├── PredictionCalculator.cs
    │   │   └── UnknownRoomSimulator.cs
    │   ├── Events/                # イベント設定モデルと予測ハンドラー
    │   │   ├── EventConfigModel.cs
    │   │   ├── EventActionType.cs
    │   │   └── EventPredictionHandler.cs
    │   └── Utils/                 # ロガーなどの共通ユーティリティ
    │       └── ModLogger.cs
    ├── Patches/                   # Harmonyパッチ群
    │   ├── RngConsumptionPatch.cs
    │   └── GameHooks.cs
    └── UI/
        ├── Components/            # モーダルや常駐ボタンなどのUI部品
        │   ├── PersistentOverlayUi.cs
        │   └── DetailedModalWindow.cs
        ├── Map/                   # マップ描画や操作に関するクラス群
        │   ├── InteractiveMapController.cs
        │   ├── InteractiveMapInputHandler.cs
        │   ├── InteractiveMapRenderer.cs
        │   └── InteractiveMapState.cs
        └── Tabs/                  # モーダル内の各タブ画面
            ├── SettingTab.cs
            ├── SimulatorTab.cs
            └── DreadCheatTab.cs

---

## 🔄 2. データの流れと設計の前提（AI・開発者向けメモ）

- **RNG（乱数）の2系統の区別（重要）:**
  - `event_rng`: そのイベント内だけで完結する抽選（消費しても他の報酬に影響しない）。
  - `rewards` (`PlayerRng.Rewards`): 戦闘報酬やポーション報酬などと共有される乱数ストリーム。**`events_config.json` の `rng_consumption` は、この共有ストリームを何回消費するかを記録している。**
- **処理の繋がり:**
  1. `events_config.json` に全イベントの解析済みデータ（`event_id`, `rng_consumption`, `rng_actions`）が格納されている。
  2. `EventPredictionHandler` が起動時にJSONを読み込み、`EventActionParser` を通じて型安全にデータを保持する。
  3. シミュレーター群（`EventQueueSimulator` 等）が `EventPredictionHandler.GetRngConsumption()` 等を呼び出し、未来の報酬を予測する。

---

## 📝 3. 残タスク・引き継ぎ後のネクストステップ

- [ ] `events_config.json` の実ファイル配置パスの確定と、`EventPredictionHandler.Initialize(path)` の呼び出し組み込み（`GameHooks.cs` または `PredictionManager.cs`）。
- [ ] `EventQueueSimulator.cs` / `PredictionCalculator.cs` 側で、選択肢ごとの `GetRngConsumption()` および `GetOptionActions()` を使ったシミュレーションロジックの接続。
- [ ] `SimulatorTab.cs` 等のUI上での動作テスト。