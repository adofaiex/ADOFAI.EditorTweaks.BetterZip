# 7-Zip

BetterZip uses the x64 `7z.dll` from 7-Zip 26.02, distributed with
[SharpSevenZip 2.0.109](SharpSevenZip/README.md).

- Project: https://www.7-zip.org/
- Copyright © 1999–2026 Igor Pavlov
- [7-Zip 26.02 source archive](https://github.com/ip7z/7zip/releases/download/26.02/7z2602-src.tar.xz)
- Most code is under GNU LGPL 2.1 or later. Parts use the BSD 2-clause
  or 3-clause license, and the RAR decoder also carries the unRAR restriction.
  See [the distribution notice](License.txt) for details.

The DLL is loaded dynamically from `ThirdParty/7-Zip/x64/7z.dll`. Users do not
need to install 7-Zip separately. Archive extraction is detected by file
signature and supports the common ZIP, RAR, 7z, TAR, GZip, BZip2, XZ and CAB
formats. Mod exports remain standard ZIP archives for game compatibility.
