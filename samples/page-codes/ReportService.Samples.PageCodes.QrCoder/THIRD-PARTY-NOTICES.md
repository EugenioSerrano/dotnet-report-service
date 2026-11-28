# Third-party notices - sample QR page-code generator

This sample is not part of the service. Its publish output - the plugin a deployment
loads through `PageCodes:Assemblies` - carries the components below, each under its
own licence. The versions are the repository's exact central pins.

## QRCoder 1.8.0

- Licence: MIT - declared by the package's own metadata
  (`<license type="expression">MIT</license>`) and published at
  https://licenses.nuget.org/MIT.
- Copyright: `Copyright © 2013-2025 Raffael Herrmann. Copyright © 2024-2025 Shane
  Krueger. All rights reserved.` - from the package's own `.nuspec`.
- Project: https://github.com/Shane32/QRCoder.
- The licence text is reproduced in [MIT](#mit-licence-text) below. It backs
  this sample page-code generator (`qrcoder-qr`); only its QR module matrix is
  used, never its image renderers.

## System.Drawing.Common 6.0.0

- Licence: MIT - declared by the package's own metadata and published at
  https://licenses.nuget.org/MIT.
- Copyright: `© Microsoft Corporation. All rights reserved.` - from the package's
  own `.nuspec`.
- Project: https://github.com/dotnet/runtime.
- The licence text is reproduced in [MIT](#mit-licence-text) below. A
  dependency of QRCoder's .NET target that the sample generator never calls.

## Microsoft.Win32.SystemEvents 6.0.0

- Licence: MIT - declared by the package's own metadata and published at
  https://licenses.nuget.org/MIT.
- Copyright: `© Microsoft Corporation. All rights reserved.` - from the package's
  own `.nuspec`.
- Project: https://github.com/dotnet/runtime.
- The licence text is reproduced in [MIT](#mit-licence-text) below. A
  dependency of System.Drawing.Common.

## MIT licence text

```text
MIT License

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
