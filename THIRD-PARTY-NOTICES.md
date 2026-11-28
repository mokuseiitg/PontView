# 第三者のソフトウェア（Third-party notices）

PontView は次のソフトウェアを使っています。PontView 自身のライセンスは [LICENSE.txt](LICENSE.txt)（MIT）です。

| 名前 | 版 | ライセンス | 入手先 | 備考 |
| --- | --- | --- | --- | --- |
| 7-Zip（7z.dll） | 25.01 | GNU LGPL 2.1（一部は unRAR の制限つき、BSD 3-clause・BSD 2-clause の部分あり） | https://www.7-zip.org/ | `lib/7-Zip/x64/`。ライセンス文は [lib/7-Zip/x64/License.txt](lib/7-Zip/x64/License.txt) |
| Everything SDK（Everything64.dll） | 1.4.1.1022 | MIT | https://www.voidtools.com/support/everything/sdk/ | `lib/Everything/x64/`。ライセンス文は [lib/Everything/x64/License.txt](lib/Everything/x64/License.txt) |
| Squid-Box.SevenZipSharp | 1.5.0.366 | GNU LGPL 3.0 | https://github.com/squid-box/SevenZipSharp | NuGet |
| SkiaSharp | 4.153.1 | MIT | https://github.com/mono/SkiaSharp | NuGet。ネイティブの libSkiaSharp には Skia（BSD 3-clause）などが含まれる。詳しくはパッケージに入っている THIRD-PARTY-NOTICES |
| LibVLCSharp | 3.9.4 | GNU LGPL 2.1 | https://code.videolan.org/videolan/LibVLCSharp | NuGet。VLC 本体は同梱しない（利用者が入れた 64 ビット版の VLC を使う） |
| Vanara（Vanara.Windows.Shell と、それが使う Vanara.Core・Vanara.PInvoke.*・Vanara.Windows.*） | 5.0.8 | MIT | https://github.com/dahall/Vanara | NuGet |

## 注意

- 7-Zip の 7z.dll の RAR を扱う部分には、unRAR のライセンスの制限があります（RAR 形式と互換のある圧縮ソフトを作るために使ってはいけない）。詳しくは 7-Zip のライセンス文を読んでください。
- LGPL のライブラリ（7-Zip・SevenZipSharp・LibVLCSharp）は、別の DLL のまま使っています。利用者は、同じ名前の DLL に差し替えて使えます。
- LGPL・GPL の全文は `licenses/` にあります（`LGPL-2.1.txt`: 7-Zip・LibVLCSharp、`LGPL-3.0.txt` と `GPL-3.0.txt`: SevenZipSharp）。
