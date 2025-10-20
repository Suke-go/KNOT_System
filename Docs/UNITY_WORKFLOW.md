# Unity作業マニュアル

MASTERDOCSに整理された体験仕様と現行コードベース（`Assets/Scripts`）を前提に、Unityエディタ上での構築・運用手順をまとめる。展示準備・試験運転時のチェックリストとして活用することを想定。

## 1. 開発環境と基本設定
- **Unityバージョン**: `6000.2.7f2`（`ProjectSettings/ProjectVersion.txt`）。別バージョンで開く場合はスクリプトAPI差分・URP設定の互換性を確認。  
- **レンダリングパイプライン**: URP構成済み。PC展示を想定して`Project Settings > Graphics`で`PC_RPAsset`を指定。必要に応じてMobile用アセットへ切り替える。  
- **Input System**: `InputSystem_Actions.inputactions`が設定済み。現状UI未実装だが、今後のマスター操作UI実装で利用予定のため削除しない。  
- **永続保存先**: ログは`Application.persistentDataPath/Sessions`配下へ書き出される。macOSでは `~/Library/Application Support/<Company>/<Product>/Sessions`。展示PCでフォルダ権限を事前確認。

## 2. シーン構成とビルド設定
- 体験シーケンスは `Bootstrap → Calibration → Session → End` の4シーンを想定。`Assets/Scenes`にテンプレシーンが存在するが、まだ内容は空。  
- **Build Settings 更新手順**  
  1. `File > Build Settings` を開く。  
  2. 既存の `SampleScene` を外す。  
  3. `Bootstrap`, `Calibration`, `Session`, `End` をこの順で追加。  
  4. `Bootstrap` をスタートシーンに指定。  
- シーン跨ぎで共通マネージャを共有する場合は、`Bootstrap`で生成して`DontDestroyOnLoad`するか、各シーンへ同じPrefabを配置するかを決定（未決事項）。

## 3. 共通マネージャ群の構成
対象スクリプトは `Assets/Scripts` に実装済み。

1. 空の `SystemRoot` GameObject を作成し、以下を階層管理。  
2. **Audioキャプチャ**  
   - 通常の`AudioSource`コンポーネントを追加し、メモ目的で`Capture`などの名前に変更しておく（Unity 6に専用のAudio Captureコンポーネントは存在しない）。`playOnAwake` OFF、`loop` ON、`spatialBlend` = 0。  
   - `DeviceManager`が`Microphone.Start`で作成するクリップをこの`AudioSource`にアサインする想定。録音機能はスクリプト側で完結するため、追加設定は不要。  
   - 出力用に `SpeakerBus` と `TactileBus` の `AudioSource` を別オブジェクトで用意。後日`AudioMixerGroup`を割り当てる。  
3. **DeviceManager**  
   - `Capture Source` に `AudioSource (Capture)` を指定。  
   - `Linked Processors` に参加者A/Bの `SignalProcessor` を2要素で登録。  
   - `Input Router` と `Data Logger` の参照を設定。  
    - `Auto Start` は開発時ON、展示運用では接続確認後に切り替える。  
   - **配置先の目安**: 共通マネージャをまとめた`SystemRoot`（空のGameObject）にアタッチすると管理しやすい。  
4. **InputRouter**（`AudioListener`があるオブジェクト＝通常は`Main Camera`）  
   - `Processor A/B` に各 `SignalProcessor`。  
   - `Speaker Output`, `Tactile Output` に各AudioSource。  
   - `Speaker Mixer Group`, `Tactile Mixer Group` を割り当て（未作成なら一旦None）。  
   - `AudioListener` が同一オブジェクトに存在することを確認。  
5. **SignalProcessor (A/B)**  
   - 各参加者ごとにGameObjectを用意し `SignalProcessor` と `BeatDetector` をアタッチ。  
   - `Beat Detector` フィールドに同一オブジェクト上の `BeatDetector` を指定。  
   - フィルタ設定（HPF 20 Hz / LPF 200 Hz、Sample Hold 10 ms）はMASTERDOCS準拠。  
6. **BeatDetector**  
   - `Heart Rate Tracker` を割り当て。`Threshold Scale` 1.6、`Min Threshold` 0.02、`Refractory` 0.25 s を初期値に実測で調整。  
7. **HeartRateTracker**  
   - `Data Logger` を参照設定。`Short Term Window` 5 s、`EMA Time Constant` はシーン長の半分を目安に変更。  
8. **DataLogger**  
   - `Root Folder Name` は既定 `Sessions` でOK。`Include Timestamp` はログ管理ポリシーに合わせて選択。  

> 推奨: `SystemRoot` をPrefab化して各シーンで再利用すると設定漏れを防げる。

### 3.1 スクリプトがアタッチできない時のチェック
- Consoleにコンパイルエラーが出ていないかを最初に確認。1つでも赤エラーがあると全スクリプトが無効扱いになる。  
- `using System;` のような名前空間不足で`Buffer.BlockCopy`などが解決できないと、`The script class cannot be found` エラーを引き起こす。  
- エラーが消えない場合は該当スクリプトを再保存→Unity側で再インポートをトリガ。必要なら`Assets > Reimport All`。  
- それでもアタッチできない場合は`Library`フォルダ削除→Unity再起動を最終手段として検討（ビルド時間がかかる点に注意）。

## 4. シーン別タスク
- **Bootstrap**: `Bootstrapper`スクリプトで常駐マネージャを`DontDestroyOnLoad`化しつつ`Calibration`シーンへ遷移。`sceneSystemRoot`にシーン内の`SystemRoot`（プレハブインスタンス）を指定し、必要なら`systemRootPrefab`へ同プレハブを割り当てておく。重複発生時は自動で破棄。  
- **Calibration**:  
  - マスターUI用Canvasを仮配置。デバイス切替・キャリブレーション開始ボタンは未実装。  
  - 波形確認用`LineRenderer`やShaderGraphを用意し、`InputRouter.CopyRecentSamples`でリングバッファからデータ取得。  
- **Session**:  
  - ビジュアル演出用カメラ・エフェクトを配置。`SignalProcessor.OnSampleHoldValue` を購読するスクリプトで心拍強度を駆動。  
  - オーディオ演出（ミックス比・リバーブ等）は`AudioMixerSnapshot`で管理する予定。制御スクリプトは今後実装。  
- **End**:  
  - 終了メッセージUI、アンビエント音源を配置。シーン終了時に `DataLogger.EndScene()` と `DataLogger.EndSession()` を呼ぶ仕組みを追加。

## 5. 試験運転フロー（エディタ）
1. `Bootstrap` シーンを開き、Play。  
2. Consoleログで `DeviceManager` が検出したマイク一覧を確認。必要なら `autoStart` をOFFにして手動で `InitializeDevice` を呼ぶ補助スクリプトを用意。  
3. 心音入力が得られると `SignalProcessor` がフィルタ処理し、`BeatDetector` がビートを検出。`HeartRateTracker` インスペクタでBPM更新を確認。  
4. シーン遷移は暫定で手動（`Scene`ウィンドウ、または一時スクリプト）。遷移前に `DataLogger.BeginScene("sceneXX")` を呼ぶことを忘れない。  
5. Play停止前に `DataLogger.EndScene()`→`EndSession()` を実行し、ログ書き出しを正常終了させる。

## 6. 未実装タスクリスト
- デバイス切替UIとホットスワップ時の例外処理。  
- シーン自動進行（フェード・演出同期）を制御するシーケンサスクリプト。  
- AudioMixer設計（スピーカー/触覚バス、シーン別Snapshot、ダッキング）。  
- 可視化スクリプト（リングバッファ波形、S1/S2表示、EMAトレンドグラフ）。  
- 緊急停止・再キャリブレーショントリガとUI連携。  
- テスト用シミュレーション入力（心音サンプル再生）および自動検証パイプライン。

## 7. トラブルシュート
- **マイクが表示されない**: OS側のマイク権限を再確認し、Unityを再起動。`Microphone.devices`ログを確認。  
- **BPMが0のまま**: 入力レベル不足またはノイズ過多。`SignalProcessor`のフィルタ・標準化設定、`BeatDetector`の閾値係数を一時的に調整。  
- **ログが出力されない**: `BeginSession/BeginScene` が呼ばれているか、`DataLogger`の`LateUpdate`が動作しているか確認。Play停止時に残る場合は暫定で`OnDisable`から`EndScene`を呼ぶ。  
- **触覚出力が無音**: `AudioMixerGroup`未割当が原因になりやすい。調整中はスピーカー出力で波形を確認しながらゲインを設定する。
