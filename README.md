# SymplyDiff

Windows 向けの軽量テキスト差分（diff）ツール。往年の DF.exe のような
「起動が速い、ドラッグ&ドロップで即比較できる、文字コードで化けない」
使い勝手を、Windows 標準搭載の .NET Framework で再現することを目指す個人プロジェクトです。

by ITアーキテクトの思考ノート（note: https://note.com/arch_notes）

## 名前について

**SymplyDiff** は、Simple（シンプル）と Symmetry（対称）を混ぜた造語です。
正しい英語の綴りは "Simply" ですが、わざと "Symply" と書いています。
左右対称に並べて比べる道具なので、sym-（対称）で始まる方が意味も通る、
という後付けの理由もあります。日本人がまたスペルを間違えた、くらいの
緩い気持ちでお読みください。

## 状態

主要機能は実装済み。ファイル比較（左右整列・行内ハイライト・移動行の
検出・全体マップ）、フォルダ比較、バイナリ解析モード（16進ダンプ）、
デザイン設定（色・フォント・タブ幅）などが動作する。
仕様の叩き台は [docs/DESIGN.md](docs/DESIGN.md) を参照。

2026-11-30 に Microsoft Store で公開済み（無料）：
[SymplyDiff テキスト差分ツール](https://apps.microsoft.com/detail/9pjmmngpg2z1)

## 方針

- Windows 専用 / C# + WPF（.NET Framework 4.8）
- 差分エンジンは UI から分離したライブラリとして実装する
- 配布コードの NuGet 依存はなし（CP932 / EUC-JP も Framework 標準機能で対応）
- 配布は **Microsoft Store（MSIX、無料）** が本線（2026-11-30 公開）。
  GitHub Releases のフォルダ版 ZIP も併行して置くが、ZIP 版は
  2026-11-26 の実機確認で、SAC がオンの環境では起動が
  ブロックされることを確認している（下記の既知の制約を参照）
- 文字コードは UTF-8 / UTF-16 / Shift_JIS（CP932）/ EUC-JP に対応し、
  保存時は元の文字コードと改行コードを保持する

## ダウンロードと使い方

**Microsoft Store 版（推奨）**：
[Microsoft Store](https://apps.microsoft.com/detail/9pjmmngpg2z1) から
入手する（無料）。インストールと更新は Store が行う。Store 版は
下記の SAC の制約を受けない。

**ZIP 版**：
[Releases](https://github.com/Arch-notes/symplydiff/releases) から
`SymplyDiff-v*-win-x64.zip` をダウンロードし、任意のフォルダに展開して
`SymplyDiff.exe` を実行する。インストールは不要。ランタイムは Windows
標準搭載の .NET Framework 4.8 を使うため同梱しておらず、ZIP の中身は
`SymplyDiff.exe` と `SymplyDiff.Core.dll` と `LICENSE` だけ。
動作環境は Windows 10 / 11（64 ビット）。

ZIP 版の初回起動時に SmartScreen の確認が出る場合は「詳細情報」→「実行」を
選んでほしい。スマート アプリ コントロール（SAC）がオンの環境での
動作は下記の既知の制約を参照。

## ビルド成果物（GitHub Actions）※開発・検証用

Actions の実行ページから成果物 `symplydiff-net48`
（`SymplyDiff.exe` + `SymplyDiff.Core.dll`）をダウンロードできる。
正式配布はこれを ZIP にしたものを Releases で行う。

## 既知の制約：スマートアプリコントロール（SAC）

ZIP 版の配布形式（.NET Framework 4.8 のマネージド exe + 自前 DLL）は、
2026-11-26 の実機確認で SAC がオンの環境では起動がブロックされた。
この制約は ZIP 版だけのもので、Microsoft Store 版は MSIX として
署名されるため影響を受けない（2026-11-30 に Store で公開済み）。

コード署名証明書は、個人事業主では証明書名が本名になるため匿名方針と
衝突し不採用。そのため配布の本線は Microsoft Store にした。
SAC はオフにしない。

## Contributors

[CONTRIBUTORS.md](CONTRIBUTORS.md) 参照（Arch-notes / Muse）。

## ライセンス

MIT License（[LICENSE](LICENSE) 参照）

日本語での要約（参考）：自由に使って、直して、配ってかまいません
（商用利用も可）。条件は、著作権表示とライセンス文を一緒に残すことだけです。
ただし無保証で、このソフトウェアを使った結果について作者は責任を負いません
（利用は自己責任でお願いします）。GitHub のライセンス表示で
「Liability / Warranty」に × が付いているのは、この「責任を負わない・
保証しない」という意味で、オープンソースでは標準的な条件です。
