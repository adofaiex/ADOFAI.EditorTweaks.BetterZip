# Third-party components

## 7-Zip

- Project: https://www.7-zip.org/
- Copyright © 1999–2026 Igor Pavlov
- [7-Zip 26.02 source archive](https://github.com/ip7z/7zip/releases/download/26.02/7z2602-src.tar.xz)
- Most code is under GNU LGPL 2.1 or later. Parts use the BSD 2-clause
  or 3-clause license, and the RAR decoder also carries the unRAR restriction.
  See [the distribution notice](License.txt) for details.
- [GNU LGPL 2.1 full text](LGPL-2.1.txt)

The x64 `7z.dll` is loaded dynamically from `ThirdParty/7-Zip/x64/7z.dll`.

## SharpSevenZip 2.0.109

- Copyright © 2009, 2010 Markovtsev Vadim and 2024 Jérémy Ansel
- [Source for 2.0.109](https://github.com/JeremyAnsel/SharpSevenZip/tree/105964f1c060481a17d20d084aacaecace92ffab)
- GNU LGPL 3.0 or later. See [the full LGPL 3 text](LGPL-3.0.txt) and
  [the GNU GPL 3 text referenced by it](GPL-3.0.txt).

The NuGet package supplies `SharpSevenZip/LICENSE.txt` for this component.
The unmodified managed assembly is distributed separately in the Mod root.

## .NET runtime components

`System.Buffers.dll` (4.6.1), `System.Memory.dll` (4.6.3),
`System.Numerics.Vectors.dll` (4.6.1), and
`System.Runtime.CompilerServices.Unsafe.dll` (6.1.2) are distributed under
the MIT License. Copyright © .NET Foundation and Contributors. See
[the full MIT text](DotNet-MIT.txt).
