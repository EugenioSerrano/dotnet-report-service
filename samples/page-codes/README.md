# samples/page-codes

## Purpose

Sample **page-code generators**: code that draws the per-page code a template
declares (`outputs.pdf.pageCode`). The service ships no code type; a deployment
supplies the generators it uses as plugins, and these samples show how one is built.

## What is here

- `ReportService.Samples.PageCodes.QrCoder/` — `qrcoder-qr`, a QR generator built on
  QRCoder 1.8.0 (MIT; notices in its folder). Option `errorCorrection`: `L`, `M`
  (default), `Q` or `H`; the area must be square. Its tests are in
  [`../../tests/Samples/ReportService.Samples.PageCodes.QrCoder.Tests/`](../../tests/Samples/ReportService.Samples.PageCodes.QrCoder.Tests/).

## Using a sample

1. Publish it:
   `dotnet publish samples/page-codes/ReportService.Samples.PageCodes.QrCoder -c Release -o <dir>`.
   The output holds the generator's assembly and its own dependencies only; the
   service's assemblies are shared with the worker, never copied.
2. Make `<dir>` visible to the render worker (it takes templates) and to the merge
   worker (it draws the code): in their images or as a mount.
3. Give **both** workers the same setting:
   `PageCodes__Assemblies__0=<dir>/ReportService.Samples.PageCodes.QrCoder.dll`.

In the local composition, set `PageCodes:Plugins:Directory` to the directory and
`PageCodes:Plugins:Assemblies:0` to the assembly path relative to it.

The library a generator uses, its licence and whether its code means the right thing
for your business are the deployment's choice — see
[`../../docs/template-authoring.md`](../../docs/template-authoring.md).
