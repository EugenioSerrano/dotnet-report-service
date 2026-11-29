# Sample templates

One sample template package per pilot dataset (see
[`../datasets/README.md`](../datasets/README.md)):

| Package | Renders | Page | Page totals | Partitioning |
|---------|---------|------|-------------|--------------|
| [`pilot-simple/`](pilot-simple/) | the simple dataset | A4 portrait | off | — |
| [`pilot-handlebars/`](pilot-handlebars/) | the simple dataset, rendered by Handlebars | A4 portrait | off | — |
| [`pilot-liquid/`](pilot-liquid/) | the simple dataset, rendered by Liquid | A4 portrait | off | — |
| [`pilot-grouped/`](pilot-grouped/) | the grouped dataset | A4 portrait | on (`amount`, 2 decimals) | by `groupId`, cut at group boundaries |
| [`pilot-volume/`](pilot-volume/) | the volume dataset | A4 landscape | on (`amount`, 2 decimals) | by `groupId`, cut at group boundaries |
| [`invoice-batch/`](invoice-batch/) | a batch of six invoices, one per page, rendered by Liquid | A4 portrait | off | — |
| [`invoice-batch-two-up/`](invoice-batch-two-up/) | the same batch, two invoices per page, rendered by Liquid | A4 portrait | off | — |
| [`invoice-charts/`](invoice-charts/) | a batch of six invoices with two charts each, one per page, rendered by Liquid | A4 portrait | off | — |
| [`invoice-qr/`](invoice-qr/) | a batch of six invoices, each with its own QR image, one per page, rendered by Liquid | A4 portrait | off | — |

Each package contains:

- `template.yaml` — the manifest: id and version, the owning consumer and the
  `shared` flag, the template engine and its version, the data contract
  (`header-items-v1`, version 1.0, with its schema), the HTML parts, the PDF
  page settings and the fields the printed document is verified against, the raw
  spreadsheet columns with their types, the partitioning and the locale defaults
  (`es-AR`, `America/Argentina/Buenos_Aires`);
- `schema.json` — the JSON Schema (draft 2020-12) of the dataset's envelope;
- `sample.json` — a small sample written by the dataset generator's
  `samples` command (25, 40 and 30 records); `verify` checks that it
  regenerates byte for byte;
- `html/` — the template parts (`document-start`, `row`, `document-end`,
  plus `group-start` and `group-end` for the grouped packages) and
  `styles.css` with the page size and margins of the manifest.

**One engine per package.** Every package declares exactly one template
engine; the three pilot packages (`pilot-simple`, `pilot-grouped`,
`pilot-volume`) are written for Scriban 7.5.1. Scriban is **not** a default
engine of the service — a package always names its engine. `pilot-handlebars`
and `pilot-liquid` are the same simple report in Handlebars 2.4.3 and
Liquid/Fluid 2.40.0.

**The invoice batch.** `invoice-batch` and `invoice-batch-two-up` are one
Liquid report in two layouts: each record is an invoice with its nested lines,
its precomputed totals, its flags and the precomputed bars of a Code 128 barcode
of its number, printed as inline SVG. Their `sample.json` is written by hand
(six fictitious invoices), not by the dataset generator. The pattern is
explained in
[Printing a batch of invoices](../../docs/template-authoring.md#printing-a-batch-of-invoices).

`invoice-batch` also declares the multi-block numbering contract
(`outputs.pdf.numbering`: a bottom-margin area, the packaged Liberation Sans at
9 pt, `Page {X} of {Y}` in `en-US`) and ships the font at
`fonts/LiberationSans-Regular.ttf` with its SIL OFL 1.1 licence in
[`invoice-batch/NOTICE.md`](invoice-batch/NOTICE.md), so a batch split into
several blocks can be stamped with the global numbering.


**The charts sample.** `invoice-charts` is a Liquid batch of six invoices, each
drawing monthly consumption bars with a trend line and an average line, and a
donut of its subtotal by line. The template computes the geometry from the
plain numbers in the record and writes every computed number into its attribute
with `num_invariant`, so the charts print the same under `es-AR` as under
`en-US`; the totals and the average are business values carried in the data.
Its `sample.json` is written by hand (six fictitious invoices, including a month
and a whole year at zero and a single-line invoice). The pattern is explained in
[Drawing a chart](../../docs/template-authoring.md#drawing-a-chart).

**The QR sample.** `invoice-qr` is the invoice batch with the barcode replaced by
a QR: each record carries `qr.text` and `qr.image`, a PNG image data URI of that
text which the producer computed before the job, and the row part prints it as
the source of an `<img>`. Its `sample.json` is written by hand (the six
fictitious invoices of `invoice-batch`, one with its QR switched off) and its
images were encoded once outside the repository; nothing in the service or the
tool generates a QR. The pattern is explained in
[Graphics and codes are computed before the job](../../docs/template-authoring.md#graphics-and-codes-are-computed-before-the-job).


**The takeable fixture family is test data, not a shipped sample.** The test
library holds `sample-gate` (three versions of one report, one engine each,
each with its `owner` and its own `sample.json`) because a version is taken only
after its sample renders; the packages here are the samples a consumer copies,
they stay Scriban and they stay as they are.

## Writing a manifest

The manifest is YAML, but only a part of it is read. A manifest is **one
document** whose root is a mapping, and it may hold:

- block and flow mappings and sequences, and comments;
- plain, single-quoted, double-quoted, literal (`|`) and folded (`>`) scalars.

It may **not** hold anchors or aliases (`&`, `*`), explicit tags (`!!str`,
`!foo`, `!`), the `%YAML` or `%TAG` directives, a second document, a key that is
not a single value, the same key twice in one mapping, or the `<<` merge key.
None of those is refused silently: a manifest that uses one is refused with the
file, the line, the column and the rule.

Two further rules follow from how a value is read:

- **Quote anything that only looks like a number.** `version: "1.0.0"` and
  `manifestVersion: "1.0"` are text, and must be quoted to stay text;
  `engineVersion: "7.5.1"` likewise. The same applies to a value that would
  otherwise read as a boolean: `culture: "no"` is the text `no`.
- **Write `true` and `false` as `true` and `false`.** The older spellings
  (`yes`, `on`, `y`) are read as text, so a flag written that way is refused.
- **Write numbers only in the form JSON can hold.** `15`, `2` and `1.50` are
  fine and keep the digits as written; `+15`, `007`, `.5`, `1.`, `0x1F` and
  `.inf` are refused.
- **Quote every field path.** `header: ["$.reportTitle"]` — a path is text.

## Choosing a version by name

A template lives in the configured template repository with **one folder per
version**: `templates/<templateId>/<version>/`. A job may name the template
only, and then the service uses the highest **release** version of it — the
versions are ordered by [Semantic Versioning 2.0.0](https://semver.org/), so
`1.10.0` is newer than `1.2.0` and a pre-release (`2.0.0-beta.1`) sorts below
its release. Build metadata (`1.1.0+build.7`) does not order anything: two
builds of the same version are of equal precedence.

A newer version that its own author has to fix is **logged and skipped**, and the
job uses the newest valid version below it, so one broken version never breaks
the jobs that name the template only. A pre-release is used only when a job names
it exactly. A folder whose name is not a version (`v1.3.0`, `1.0`) is not a
version. A version published more than once is never picked: the service logs the
conflict and skips the version, a by-name job uses the newest release below it,
and a correction is published under a new version.

## What a package says about itself

- `owner` — the consumer the version belongs to, required. A version that names
  no owner, or names one that is not a consumer identifier, is refused.
- `shared` — optional, `false` when absent. `true` lets every consumer use the
  version; until sharing is decided across consumers, a version is visible to
  its owner only.
- `outputs.pdf.verification.anchors` — required for every package that declares
  PDF output: two lists of field paths, `header` and `item`, naming every field
  the parts print **as is and unconditionally**. Either list may be empty, but
  only when written as an empty list. A field printed through a formatter,
  truncated on purpose or printed under a condition is not an anchor.

The part paths of a document live under `parts`:

```yaml
outputs:
  html:
    parts:
      documentStart: html/document-start.html.sbn
      row: html/row.html.sbn
      documentEnd: html/document-end.html.sbn
    styles: [html/styles.css]
```

The document the product serves lives at the package root, so a part names a
stylesheet by its path from the package root: `href="html/styles.css"` for the
file the manifest declares as `html/styles.css`. A part that names the file
relative to its own folder (`href="styles.css"`) asks for a file the package does
not hold; the print loses its stylesheet and the report is refused.

**The parts are rendered.** Each package declares its engine, and these three are
written for Scriban 7.5.1. The simple package is printed as it ships by the
rendering suite, which asserts that the product's own verification accepts the
report. The two packages that declare page totals are not printed by that case —
the product does not yet print page totals — so their printability is not claimed
here. The parts use only the `header`, `item`, `group` and `aggregates` context
names, write every text value through `html.escape` and write numbers as
received.
