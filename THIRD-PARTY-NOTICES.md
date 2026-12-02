# Third-party notices / 権利表記

## ライセンスの範囲

このリポジトリのファイルは、下の「MIT License の対象外のもの」を除いて、MIT License で公開しています（[LICENSE](LICENSE)。Copyright (c) 2026 歌うＬＩＮＥ彼氏。配布 Zip では `licenses/LICENSE.txt`）。

MIT License の対象外のもの:

- 日本語訳: `translation/ja-JP.strings` と、配布物でこの翻訳を含むもの（`AlongTheEdgeJP.exe` に内蔵した翻訳と `manual-install/locales/ja-JP/localizable.strings`）。下の「Along the Edge（原作）」を参照してください。
- 同梱フォント: `fonts/` の M PLUS Rounded 1c（SIL Open Font License 1.1）。下の「M PLUS Rounded 1c（同梱フォント）」を参照してください。
- 配布用の exe に内蔵した .NET（exe の実行ホストに組み込まれたランタイム本体は Microsoft .NET Library License、ライブラリは .NET Foundation and Contributors の MIT License）と、`build/licenses/` にあるライセンス文と表記。下の「.NET Runtime（配布用 exe に内蔵）」を参照してください。

## Along the Edge（原作）

- "Along the Edge" © Nova-box. All rights reserved. ゲームの名称（作品名・人名・地名など）と文章の権利は Nova-box にあります。
- このプロジェクトは Nova-box とは関係のない、非公式の有志翻訳です。
- `translation/ja-JP.strings` は、ゲームの文章と名称を日本語に翻訳したものです。配布物では、`AlongTheEdgeJP.exe` に内蔵した翻訳と `manual-install/locales/ja-JP/localizable.strings` が、この翻訳です。Nova-box が公開しているファン翻訳のガイドライン（<https://www.nova-box.com/fantranslation-howto/>。2026-12-02 確認）に沿って、原文に忠実な翻訳として公開しています。
- リポジトリと配布物には、ゲームのファイル・画像・音声と、ゲームの原文（英語・仏語）は含まれていません。

## M PLUS Rounded 1c（同梱フォント）

- Copyright 2016 The Rounded M+ Project Authors.（デザイン: Coji Morishita, M+ Fonts Project）
- SIL Open Font License, Version 1.1 — 全文はリポジトリの [fonts/OFL.txt](fonts/OFL.txt)（配布 Zip では `licenses/OFL.txt`）
- 入手元: Google Fonts（<https://github.com/google/fonts/tree/main/ofl/mplusrounded1c>）。Version 1.060 の Regular と Bold を、改変せずに同梱しています。

## アプリのアイコン

- アイコンの「あ」は、Zen Maru Gothic Bold（Copyright 2021 The Zen Maru Gothic Authors。SIL Open Font License 1.1）で描いた画像です。フォントのデータは含みません。

## .NET Runtime（配布用 exe に内蔵）

配布用の `AlongTheEdgeJP.exe` は、.NET ランタイム（.NET と Windows Desktop / Windows フォーム）を内蔵した、自己完結型の単一ファイルアプリです。

- 実行ホストとランタイム本体: exe の実行部分は .NET の単一ファイル用ホスト（Microsoft.NETCore.App.Host.win-x64 の `singlefilehost.exe`）で、.NET ランタイム（CoreCLR）が組み込まれています。Microsoft は、Windows で単一ファイルとして発行したアプリに含まれる .NET ランタイムを、Microsoft .NET Library License で提供しています（<https://github.com/dotnet/core/blob/main/license-information-windows.md>）。
  - 全文: 配布 Zip の `licenses/dotnet/dotnet-library-license.txt`（リポジトリでは [build/licenses/dotnet-library-license.txt](build/licenses/dotnet-library-license.txt)。exe の作成に使った .NET SDK に付属するライセンス文の写しです。最新版: <https://dotnet.microsoft.com/dotnet_library_license.htm>）
  - `AlongTheEdgeJP.exe` を使用または再配布する人は、この部分について、Microsoft .NET Library License の条件に同意したものとします。再配布するときは、`licenses` フォルダも同梱してください。
  - このランタイムは、Windows エラー報告（WER）のクラッシュレポートに .NET の情報を追加します。レポートを Microsoft に送るかどうかは、Windows の設定によります。Microsoft のプライバシーに関する声明: <https://go.microsoft.com/fwlink/?LinkId=528096>
- .NET のライブラリ（exe に内蔵した `System.*.dll` や `System.Windows.Forms.dll` など）: Copyright (c) .NET Foundation and Contributors. MIT License（全文は下記）。
- 配布 Zip の `licenses/dotnet/` に、次のライセンス文と表記を同梱しています。
  - `Microsoft.NETCore.App/LICENSE.TXT` と `Microsoft.NETCore.App/THIRD-PARTY-NOTICES.TXT`: .NET ランタイムのライセンスと、ランタイムが使っているサードパーティ製コンポーネントの表記（exe の作成に使ったランタイムパックに含まれるものを、そのまま同梱しています）
  - `Microsoft.WindowsDesktop.App/LICENSE.TXT`: Windows Desktop のライセンス（ランタイムパックに含まれるものを、そのまま同梱しています）
  - `Microsoft.WindowsDesktop.App/THIRD-PARTY-NOTICES.TXT`: Windows フォームが使っているサードパーティ製コンポーネントの表記（ランタイムパックには含まれていないため、<https://github.com/dotnet/winforms/blob/release/10.0/THIRD-PARTY-NOTICES.TXT> の写しを、リポジトリの [build/licenses/winforms-third-party-notices.txt](build/licenses/winforms-third-party-notices.txt) から同梱しています）
  - `dotnet-library-license.txt`: Microsoft .NET Library License（上記）
  - `apache-2.0.txt`: Apache License 2.0 の全文（`Microsoft.NETCore.App/THIRD-PARTY-NOTICES.TXT` は、Apache License 2.0 のコンポーネントについて、ライセンスの名前と URL だけを記載しているため。リポジトリの [build/licenses/apache-2.0.txt](build/licenses/apache-2.0.txt) から同梱しています）

```
The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## 商標

Steam は Valve Corporation の商標です。その他の名称は各権利者の商標です。
