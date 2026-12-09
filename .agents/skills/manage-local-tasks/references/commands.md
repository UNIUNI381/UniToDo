# taskctl参照

操作規則は [SKILL.md](../SKILL.md)。ここでは必要なコマンド・入力形式だけを確認する。

## コマンド

```text
now|list [--json]
get TASK-ID [--json]
add ... --verify --json | update ID --file task.json --verify --json
start|complete|continue|interrupt|postpone|cancel ID --verify --json
delete ID --confirm ID
draft-create --file draft.json --idempotency-key KEY --verify --json
draft list [--project PROJECT-ID] --json
draft get BATCH-ID --json
project list|resolve|prepare|create|update|archive|alias-add|context-add|context-update
calendar-sync
estimate-history [--project PROJECT-ID] [--category 仕事|私用] [--search 語句] [--limit 1～20] --json
time active|list|start|stop|add|update|extend|confirm|void|report [--json]
```

不明なオプションは`taskctl <コマンド> --help`で確認する。

## 見積の比較に使う実績

`taskctl estimate-history [--project IDまたは表記] [--category 仕事|私用] [--search 語句] [--limit 1～20] --json` で、実績がある完了タスクを最終作業日時の新しい順に取得する。既定は仕事の直近8件。プロジェクトを省略すると区分内の全プロジェクトが対象になる。検索語は名称・詳細・完了条件の部分一致。

各件に `taskIdentifier`、`projectIdentifier`、`title`、`details`、`completionCondition`、`estimatedMinutes`、`actualMinutes`、`lastWorkedAt` が含まれる。該当なしは空配列。

## 短いJSON入出力

UniToDo専用会話では専用PATHの`taskctl`を直接実行する。通常のCodexはスキルのラッパーを使用する。

- すべての`--file`入力は`--file -`で標準入力のJSONオブジェクトを読める。既存ファイル入力も使用可能。
- `--json`は字下げなし・日本語をUnicodeエスケープしないJSONを返す。
- 読取では`--fields "identifier,title,projectIdentifier,status"`で必要項目だけを選ぶ。PowerShellでは値を必ず引用符で囲む。`--json`は省略できる。ネストは`recommendation.task.title`形式。配列の件数、null、空配列を保持する。存在しない項目はエラー。ただしnull・空配列の内部の項目名は検証できない。
- 対応する読取は`now/list/get`、`project list`、`draft list/get`、`time active/list/report`、`estimate-history`。`project prepare/resolve`と更新応答は確認情報・警告を省略しない。
- 書込み前後の確認にはID、projectIdentifier、状態、変更対象を必ず含める。単一タスクは`get ID`を使う。
- タスクの追加・更新・状態操作と下書き登録の`--verify`はCLI内で保存後に再取得する。JSONは`{saved,verified,identifier,writeResult,readback,warning}`で、`verified: true`なら別途`get`しない。確認失敗は保存済みの可能性を保持して終了コード3となるため、自動再送しない。

PowerShell 7での例（5.1では日本語を保つため同じコマンドの先頭に`$OutputEncoding=[Text.Encoding]::UTF8;`を付ける）:

```powershell
'{"details":"確認済みの補足"}' | taskctl update TASK-ID --file - --json
taskctl get TASK-ID --fields "identifier,projectIdentifier,status,details"
```

長文や引用符を含むJSONには、PowerShellの単一引用符のヒアストリングを使う。本文中の`$`やバッククォートを展開しない。

## 権限エラー

UniToDo専用会話では権限不足を報告して停止する。通常のCodexではローカル接続の権限拒否を避けるため、最初から実行ツールの`sandbox_permissions: "require_escalated"`でラッパーを呼ぶ。これはWindowsの管理者昇格ではなく、通常ユーザーでサンドボックス外から実行する指定。

承認prefixは`["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", "<ラッパー絶対パス>"]`までに限定し、コマンド名やタスクIDは含めない。継続許可を求める場合は、この配列を実行ツールの`prefix_rule`へ渡す。ユーザーが継続利用を許可したルールは`$CODEX_HOME/rules/`（未設定時は`~/.codex/rules/`）へ保存すると全プロジェクトで利用できる。ルールを手動追加した後はCodexを再起動する。

ルールは文字列で照合される。インストーラーは`powershell`・`powershell.exe`・Windows PowerShellの絶対パス、および同じラッパーのパス区切り`\`・`/`を登録する。Skillの標準形は上の`powershell -NoProfile -ExecutionPolicy Bypass -File`とし、引数の並びを固定して単独で呼ぶ。`pwsh -Command`や`& <ラッパー>`などの別形式は同じ許可に一致するとは限らない。承認が繰り返される場合は、実行指定を外すのではなく、ルールの読込みと実際の呼出形式・絶対パスの一致を確認する。

終了コード126は実行・ローカル接続の権限拒否。許可ルールと実行指定を確認し、許可されていない別経路で迂回しない。`--help`の成功やサンドボックス内のプロセス検索だけでは本体の稼働・接続可否を判定しない。

`--fields`の値を引用符で囲まないカンマ区切りにすると、PowerShellの配列構文になり、単独コマンドの許可ルールが適用されない場合がある。`--fields "identifier,status"`のように1つの文字列として渡す。

外側のPowerShellがネイティブ終了コード126を実行ツール上の1へ変える場合がある。実行ツールの1だけで権限拒否を判定せず、標準エラーの診断も確認する。正確な終了コードが必要な呼出しでは外側で`exit $LASTEXITCODE`を明示するが、複合コマンドの許可判定は単独のラッパー呼出しと異なる可能性がある。

## PowerShell 5.1

- 日本語を含む`.ps1`はUTF-8 BOM付きにする。`apply_patch`後に必要なら次で変換する。

```powershell
$content = Get-Content -LiteralPath $scriptPath -Raw -Encoding UTF8
Set-Content -LiteralPath $scriptPath -Value $content -Encoding UTF8
```

- Markdownは`Get-Content -LiteralPath $path -Encoding UTF8`で読む。
- JSON配列はパイプライン内で直接`@(...)`に包まない。

```powershell
$jsonText = $commandOutput -join [Environment]::NewLine
$parsedItems = $jsonText | ConvertFrom-Json
$items = @($parsedItems)
if ($items.Count -eq 1 -and $items[0] -is [array]) {
    throw "JSON配列が二重化されています。"
}
```

- ID検索は一致件数が1件であることを確認する。

```powershell
$matches = @($items | Where-Object { $_.identifier -eq $targetIdentifier })
if ($matches.Count -ne 1) { throw "対象IDの一致件数が不正です。" }
```

## 手動バックアップ

完全削除など、復元が難しい変更の直前に限り、UniToDoのループバックAPIでオンラインバックアップを作成する。タスク、プロジェクト、作業時間の操作にはこのAPIを使わない。

```powershell
$backupResult = Invoke-RestMethod -Method Post -Uri "http://127.0.0.1:48120/api/v1/backup"
if ([string]::IsNullOrWhiteSpace([string]$backupResult.backupPath)) {
    throw "UniToDoの手動バックアップを確認できませんでした。"
}
```

APIが失敗した場合は破壊的な変更を実行しない。返されたパスのDB内容を直接開いたり、Gitや文書へコピーしたりしない。

## 期限の解決

期限未指定は期限なしではない。期限を述べられていない新規タスクは`deadlineOrigin: "auto"`にし、`prepare`が返した既定期限との一致を登録後に確認する。`none`と`--no-deadline`は、ユーザーが期限なしを明示した場合だけ使う。

相対期限の基準は次の順で選び、絶対日時へ変換して`explicit`で登録する。

1. ユーザーが示した基準日時
2. プロジェクトに既定期限があれば`prepare.nextDefaultDeadlineAt`
3. プロジェクトなし、または既定期限なしなら現在のローカル日時

「来週」は選んだ基準の7日後とする。プロジェクト既定を基準にした場合は未指定の曜日・期限種別を維持する。日時を一意に決められなければ登録前に確認する。

日付を指定・解決した期限で時刻未指定ならローカル20:00を補い、オフセット付き日時で渡す。明示された0時などは維持する。期限全体の未指定は `auto` で扱い、日付を勝手に追加しない。

## タスクの部分更新

`update ID --file changes.json --json`は指定項目だけを更新する。省略は現状維持、`null`はnullable項目の解除、`[]`は配列の解除。名称の空白、未知・重複項目、不正な型、ID変更は保存前に拒否する。

締切だけを変えるJSON例：`{"deadlineAt":"2026-09-10T18:00:00+09:00","deadlineOrigin":"explicit"}`。期限種別を省略すると現在の種別を維持する。`deadlineAt`だけでも由来は自動的に`explicit`になる。期限解除を指示された場合は`{"deadlineAt":null}`を使う。

## 延期

`postpone ID --minutes 60 --verify --json` は実行可能へ戻し、作業タイマーを停止し、延期回数を加算する。開始可能日は実行時刻から指定分数後になる。日付指定の延期は、先にこの状態操作を検証してから `update ID --file - --verify --json` で指定の `earliestStartAt`・`deadlineAt` を設定する。最後の読戻しで状態と指定日時を確認する。途中失敗では後続・再送を止め、反映済みの操作を報告する。

## 新規登録用の最小タスクJSON

```json
{
  "identifier": "",
  "projectIdentifier": "PROJECT-ID",
  "category": "仕事",
  "title": "成果物を確認する",
  "status": "実行可能",
  "deadlineAt": null,
  "deadlineType": "目安",
  "deadlineOrigin": "auto",
  "estimatedMinutes": 30,
  "remainingMinutes": 30,
  "importance": 3,
  "dependencyIdentifiers": [],
  "requiredContext": "PC",
  "completionCondition": "確認結果が記録されている"
}
```

状態は`受信箱`、`下書き`、`要確認`、`実行可能`、`実行中`、`待機中`、`完了`、`中止`。期限種別は`厳守`、`目安`、`なし`。

## 最小下書きJSON

```json
{
  "parentIdentifier": "PARENT-ID",
  "title": "長期タスクの分解",
  "idempotencyKey": "PROJECT-DECOMPOSE-V1",
  "tasks": [
    {
      "identifier": "",
      "projectIdentifier": "PROJECT-ID",
      "parentIdentifier": "PARENT-ID",
      "title": "最初の作業",
      "status": "下書き",
      "estimatedMinutes": 45,
      "remainingMinutes": 45,
      "importance": 3,
      "dependencyIdentifiers": [],
      "completionCondition": "成果が保存されている",
      "aiReferenceKey": "WORK-01"
    }
  ]
}
```

`aiReferenceKey`は必須かつバッチ内一意にする。下書き間の依存はこのキーで指定し、承認はローカル画面で行う。

## プロジェクトJSON

```json
{
  "identifier": "PROJECT-EXAMPLE",
  "canonicalName": "サンプル案件",
  "aliases": [{ "aliasText": "サンプルPJ" }],
  "contextDocuments": [{
    "title": "進行ルール",
    "contentMarkdown": "成果物は提出前に内部レビューを行う。",
    "priority": 5,
    "enabled": true
  }],
  "deadlineRule": {
    "weekday": 5,
    "localTime": "17:00",
    "deadlineType": "目安",
    "enabled": true
  }
}
```

曜日は1（月曜）～7（日曜）。背景情報単独の入力は `contextDocuments` 内のオブジェクト形式を使う。
