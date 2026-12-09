# UzukiLab.ORiN3.Exporter

ORiN3 プロバイダーから値を集めて、Prometheus 形式（`/metrics`）で公開する中継アプリです。
Prometheus がこれを定期的に取り込み、Grafana で複数の機器をまとめて見える化します。

```
機器 ──(BLE / MQTT など)── ORiN3 プロバイダー ── Remote Engine
                                     │
                         UzukiLab.ORiN3.Exporter  ── /metrics ──> Prometheus ──> Grafana
```

- プロバイダーごとの処理は**設定ファイルだけ**で決まります。アプリにはプロバイダー固有のコードがありません。
- 値の取り方は 3 種類です。
  - **variables**: Variable を一定間隔で読む（例: SwitchBot 温湿度計の温度）
  - **events**: Event の通知を受け取る（例: MQTT のメッセージ。JSON の差分はマージして全体を保持）
  - **writes**: Variable に一定間隔で書く（例: Bambu Lab プリンターへの pushall 要求）
- 一定時間（既定 15 分）更新がない系列は `/metrics` から消えます（Prometheus の staleness の考え方に合わせています）。

> 本アプリは DENSO WAVE 社とは関係のないサードパーティ製です。ORiN は DENSO WAVE 社の登録商標です。

## 動作環境

- .NET 8
- ORiN3 Remote Engine（1.2.9 で確認）と、使うプロバイダーがインストール済みであること
- 動作確認の状況は「[確認状況](#確認状況)」を参照

## 使い方

```powershell
# 設定ファイルの確認だけ
UzukiLab.ORiN3.Exporter.exe exporter.json --check

# 起動（既定では http://0.0.0.0:9464 で待ち受け）
UzukiLab.ORiN3.Exporter.exe exporter.json
```

| URL | 内容 |
|---|---|
| `/metrics` | Prometheus テキスト形式 0.0.4 |
| `/healthz` | プロセスが動いていれば 200。本文に各プロバイダーの up / down |

Prometheus 側の設定例:

```yaml
scrape_configs:
  - job_name: orin3
    scrape_interval: 30s
    static_configs:
      - targets: ["127.0.0.1:9464"]
```

## 設定ファイル

`exporter.sample.json` が見本です（SwitchBot 温湿度計 1 台と Bambu Lab A1 mini 1 台）。
コメント（`//`）と末尾のカンマが使えます。

```jsonc
{
  "remoteEngine": "http://127.0.0.1:7103",   // 既定値
  "listen": "http://0.0.0.0:9464",           // 既定値
  "staleAfter": "15m",                       // 既定値
  "providers": [
    {
      "name": "switchbot",                   // source ラベルになる
      "id": "712BDE73-863E-4146-9542-364715B7909B",
      "version": "1.0.0-beta.3",
      "objects": [ /* Controller の木構造 */ ]
    }
  ]
}
```

### objects（Controller）

| 項目 | 内容 |
|---|---|
| `controller` / `type` / `option` | ORiN3 の CreateController にそのまま渡す名前・型名・オプション |
| `connect` | `true` なら作成後に Connect する |
| `labels` | この Controller 以下のすべての指標に付くラベル（子は親のラベルを引き継ぐ） |
| `children` | 子 Controller |
| `variables` / `events` / `writes` | 下記 |

オプションの値を `{ "fromFile": "secrets/xxx.txt" }` と書くと、設定ファイルからの相対パスでファイルの中身（前後の空白は除去）を読み込みます。
パスワードなどを設定ファイルに直接書かないために使ってください。

### variables

```jsonc
{ "name": "Temperature", "valueType": "double", "type": "…TemperatureVariable, …",
  "option": { "@Version": "1.0.0" }, "every": "30s",
  "metric": "env_temperature_celsius", "help": "Air temperature." }
```

`valueType` は Variable の値の型で、プロバイダーが宣言している型と**一致させる必要があります**（ORiN3 が作成時に照合し、違うと
「The type of argument is invalid」で失敗します）。`object`（既定）/ `string` / `double` / `float` / `int` / `long` / `bool` / `datetime`。
数値型と `datetime` は null を許す型（`double?` など）として作ります。SwitchBot Meter Provider では、温度・湿度・露点・飽差・絶対湿度が
`double`、電池と RSSI が `int`、IsAlive が `bool` です。`option` の `@Version` も必須です。

値が JSON 文字列やオブジェクトの場合は `metrics` に `path`（`$.a.b[0]` 形式）か `field` を並べます。

### events

```jsonc
{ "name": "Report", "type": "…StringMessageReceivedEvent, …", "option": { … },
  "payload": { "field": "Payload", "format": "json", "merge": true },
  "metrics": [
    { "metric": "printer_progress_percent", "path": "$.print.mc_percent" },
    { "metric": "printer_state", "path": "$.print.gcode_state",
      "convert": { "stateSet": ["IDLE", "PREPARE", "RUNNING", "PAUSE", "FINISH", "FAILED"] } }
  ] }
```

- `format: "value"` なら各 metric の `field` で通知の項目を選びます。
- `merge: true` は差分だけ届く JSON（Bambu Lab など）向けです。受け取った差分を手元の全体に重ねてから値を取り出します。

### writes

```jsonc
{ "name": "Request", "type": "…StringMessageVariable, …", "option": { … },
  "message": "{\"pushing\":{\"sequence_id\":\"0\",\"command\":\"pushall\"}}", "every": "10m" }
```

起動時に 1 回、その後 `every` ごとに書き込みます（最短 5 分）。

### convert（値の変換）

| 項目 | 内容 |
|---|---|
| `regex` | 文字列から最初のグループを取り出して数値にする（例: `"-43dBm"` → `-43`） |
| `multiply` | 掛け算（例: 分 → 秒で `60`） |
| `equals` | その文字列と一致すれば 1、それ以外は 0 |
| `stateSet` | 状態ごとに 1 系列（`state` ラベル）を出し、現在の状態だけ 1 にする |

文字列以外の値は、数値・真偽値（1/0）・日時（UNIX 秒）として扱います。

## 自身の指標

| 指標 | 内容 |
|---|---|
| `orin3_exporter_source_up{source}` | プロバイダーに接続し、オブジェクトを作り終えていれば 1 |
| `orin3_exporter_updates_total{source}` | 書き込んだ系列の数 |
| `orin3_exporter_errors_total{source,reason}` | `start` / `read` / `write` / `payload` / `event` ごとの失敗数 |

失敗したときはプロバイダーを作り直します（5 秒から倍々で最大 5 分待つ）。Variable の読み取りは 3 回続けて失敗したときに作り直します。

## Bambu Lab プリンター（MQTT Provider）のメモ

- プリンターを「LAN Only」と「開発者モード」にします。
- `Password` は ORiN3 Configurator で暗号化したアクセスコードです（平文は受け付けられません）。
- TLS: `CA Path` に Bambu Lab の CA 証明書、`SNI Hostname` にプリンターのシリアル番号を指定します。MQTT Provider は TLS のときクライアント証明書（`Certificate Path`）も必要なので、自己署名のダミー証明書を指定しています。
- `pushall` は 5 分より短い間隔で送らないでください。

## 開発

```bash
dotnet build
dotnet test
```

- `src/UzukiLab.ORiN3.Exporter.Core` … 設定・変換・指標・実行ループ。ORiN3 に依存せず、テストではフェイクを使います
- `src/UzukiLab.ORiN3.Exporter` … ORiN3 クライアントとの接続、HTTP 公開
- `tests/` … 単体テスト（A1 mini の実機レポートを使ったテストを含む）

## 確認状況

- 単体テスト: すべて成功
- 実機（ノートPC、Remote Engine 1.2.9）:
  - SwitchBot 温湿度計（SwitchBot Meter Provider 1.0.0-beta.1）: 気温・湿度・露点・飽差・RSSI・受信中を取得できた
  - Bambu Lab A1 mini（MQTT Provider 1.0.0）: 状態・進捗・層・温度・電波を取得できた（差分マージと pushall も動作）
- 気になっている点: 短時間に起動・強制終了を繰り返したあと、A1 mini への接続がしばらくタイムアウトし続けた（プリンター側に古い接続が残る？ 未確認）

## ライセンス

MIT
