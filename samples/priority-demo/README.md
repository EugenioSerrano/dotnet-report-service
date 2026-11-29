# Priority demo

A self-contained console example that makes the service's job priority visible end
to end against a local composition: it submits a large invoice batch at `low`
priority and **N one-page reports at `normal` priority all together**, each with
its own data and its own job, while the batch is rendering. The batch and the N
one-page reports are independent jobs on dedicated per-class workers; the example
shows the one-page reports leaving while the batch is still rendering, and writes
each PDF to its own `output/` directory **the moment its job succeeds**.

The N one-page reports simulate different users asking for the same report with
their own data: every request carries the same local `dev-consumer` identity, and
the difference is the data (invoice number, customer) and the job. A run uses one
large batch and 1 to 10 one-page reports.

## The example's layout

```
samples/priority-demo/
  ReportService.Samples.PriorityDemo/   the console project (the code)
  templates/invoice-batch/              the example's own copy of the batch package
  templates/invoice-qr/                 the example's own copy of the one-page package
  data/                                 the committed reference data (covering run 5)
  output/                               the PDFs, written per success (git-ignored)
  README.md
```

The example is self-contained: it carries its own copies of the two template
packages under `templates/` and its reference data under `data/` (committed, see
below), and writes the N + 1 PDFs into `output/`. It therefore duplicates the
packages under [`../templates/`](../templates/), which stay in place for the
other docs and are not moved or changed; the duplication is deliberate and
accepted. The `invoice-batch` copy carries the multi-block numbering contract,
the packaged Liberation Sans font and its notice.

A run from **any directory** leaves the templates, the data and the PDFs in the
example; every option can be overridden.

### The committed data

`data/` carries the four files of the example's covering run 5
(US-000.BOLT-132, 2026-11-29) — `batch-low.json` (5,000 invoices) and
`one-page-1.json` … `one-page-3.json` — committed as the example's reference,
so a demo starts with its data ready. A run generates the files again **in
place**: the header's `batchId` and `generatedAt` differ on every run, so
`data/` is expected to show as modified after a run — commit the new
reference or restore it. The PDFs in `output/` stay git-ignored.

## Prerequisites

- .NET 11 SDK (the repository's `global.json`).
- Docker, for the composition's Temporal engine, object storage and workers.
- The product repository checked out at the baseline the example was written
  against.
- The local API registry declares `dev-consumer` (`src/ReportService.Api/consumers.json`).

## Start the local composition

From the repository root, start the composition with one render and one merge
worker per priority class, and with an aging wait long enough that the batch
stays on its declared class for the whole run:

```
dotnet run --project src/ReportService.AppHost -- --Composition:PriorityClassWorkers=true --Priority:Aging:Wait=00:30:00
```

Without `--Composition:PriorityClassWorkers=true` the composition runs only the
`normal` class's workers: a `low` batch waits on its queue and never renders.

Open the Aspire dashboard and read the endpoint it shows for the **`api`**
resource (for example `http://localhost:54321`). That endpoint is the example's
required `--api` value.

## Run the example

From any directory:

```
dotnet run --project <repository>/samples/priority-demo/ReportService.Samples.PriorityDemo -- --api http://localhost:54321
```

The run publishes the example's own template copies, writes the generated data to
`samples/priority-demo/data/` (overwriting the committed reference), and writes
the PDFs to `samples/priority-demo/output/` as each job succeeds.

### Options

| Option | Default | Meaning |
|--------|---------|---------|
| `--api <URI>` | required | The endpoint the Aspire dashboard shows for the `api` resource; `http://` or `https://`. |
| `--consumer <ID>` | `dev-consumer` | The declared consumer every request carries; it must match the templates' owner. Every job uses it. |
| `--invoices <N>` | `5000` | Invoice-batch records, 2001 to 10000, one page each. |
| `--small-reports <M>` | `3` | One-page reports submitted together, 1 to 10. |
| `--batch-template <ID>` | `invoice-batch` | The batch template identifier. |
| `--small-template <ID>` | `invoice-qr` | The one-page template identifier. |
| `--template-version <VERSION>` | `1.0.0` | The version published to the local source and requested by every job. |
| `--template-source <DIR>` | the sample's checkout `/.template-source` | The local template-source root the composition mounts. |
| `--batch-template-dir <DIR>` | the example's `templates/invoice-batch` | The batch package to publish. |
| `--small-template-dir <DIR>` | the example's `templates/invoice-qr` | The one-page package to publish. |
| `--data-dir <DIR>` | the example's `data/` | Where the generated data files are written and kept. |
| `--output <DIR>` | the example's `output/` | Where the PDFs are written as each job succeeds. |
| `--big-priority <CLASS>` | `low` | The batch's priority: `low`, `normal` or `high`. |
| `--small-priority <CLASS>` | `normal` | The one-page reports' priority: `low`, `normal` or `high`. |
| `--timeout <HH:MM:SS>` | `00:30:00` | The whole-run timeout. |
| `--help`, `-h` | — | Print the usage block and exit. |

The three path defaults under the example (`templates/`, `data/`, `output/`) are
derived from the example's **own checkout** — the location of its assembly — so a
run from a scratch directory still writes there; an explicit option still wins,
and the current directory is the fallback when the assembly's location holds no
solution file. The template-source default is the repository root the assembly
sits in.

The example publishes both packages into the template source itself before any
API call: a package that is already published with the same bytes is skipped, and
a version that exists with different bytes is refused (the source never
republishes a version — clear an older source or publish under a new version).

### Exit codes

| Code | Meaning |
|------|---------|
| `0` | The demo passed: the batch and every one-page report ended `succeeded`, and every one-page report ended while the batch was still `running`. |
| `1` | A service or demo failure: the API is unreachable, a request was refused, an upload was rejected, a job failed, a template/source/owner precondition failed, or the batch ended before the last one-page report. |
| `2` | Invalid arguments. |

## What a run does

1. Publishes the example's `invoice-batch` and `invoice-qr` copies to the local
   template source, idempotently.
2. Generates one batch of 5,000 invoice records into `data/batch-low.json` and N
   one-page documents into `data/one-page-1.json` … `data/one-page-<M>.json`,
   each with a distinct invoice number and customer. The files are **kept** — a
   run overwrites the committed reference.
3. Uploads the batch and all N one-page documents and waits until every upload is
   `ready` before submitting any job.
4. Submits the batch at `low`, and waits until it is `running` with stage
   `rendering-pdf` and at least one block.
5. Sends the N one-page job requests **together** at `normal` — one upload each,
   no one-page job waits for another to be submitted.
6. Follows every job, printing one timeline line per change with the job's tag
   (`BAT`, `SM1` … `SMN`), its status/stage, `declared/effective` priority, its
   blocks and its pages.
7. **Downloads each PDF the moment its job succeeds**: `output/small-normal-<k>.pdf`
   for each one-page job as it succeeds (while the batch is still rendering), and
   `output/big-low.pdf` when the batch succeeds. Each path and size is printed as
   it is written.
8. Prints the files written, the summary — every job's acceptance-to-success time,
   the batch's progress when the last one-page report succeeded, the first
   one-page job's template take — and the verdict.

### Expected output

- The batch `BAT` is dispatched on `low` (`priority low/low`) and renders the
  low-class worker.
- The one-page jobs `SM1` … `SMN` are dispatched on `normal`
  (`priority normal/normal`); the normal render worker takes them one at a time
  while the batch continues on the low worker.
- Every one-page job ends `succeeded` while the batch is still `running`; its PDF
  appears in `output/` at that moment. The batch later ends `succeeded`, and its
  PDF appears then.
- On a **fresh** composition whose metadata does not yet hold the `invoice-qr`
  version, the first one-page job to resolve the version carries the service's
  take: it renders the package's own sample (six invoices with a QR) on the
  `normal` class, which adds a few seconds to that job. The other one-page jobs
  reuse the taken version and are faster, and a second run with the version
  already taken is faster still. This is the service's real behavior, not an
  example defect.

## Defaults and local limits

- **5,000 invoices by default** (one page each): the safe run for the local
  composition's merge worker, which runs with a **512 MiB** memory limit.
- **10,000 invoices is the documented ceiling**: the example document capacity
  is 10,000 pages / 37,748,736 bytes, and the measured 10,000-page synthetic
  assembly already uses 389 MiB of the merge worker's memory.
- **More than 10,000 invoices is refused** with exit code 2 before any upload,
  naming the 10,000-page example capacity and the 512 MiB merge worker. A
  20,000-invoice request fails the same way; the example never sends it.
- `--small-reports` accepts 1 to 10; the default is 3.

## Tests

None: the example is scoped out of automated tests. Its verification is the
end-to-end run against the real local composition, which is the demo itself.

## Troubleshooting

- **The batch never renders and no page arrives.** The composition was probably
  started without `--Composition:PriorityClassWorkers=true`, so no worker serves
  the `low` class and the batch waits on its queue. The example prints a hint after
  two minutes without a page. Start the composition with the command above.
- **The batch is promoted away from `low`.** The batch's effective priority
  changed: the aging wait elapsed. Restart the composition with
  `--Priority:Aging:Wait=00:30:00`, and check the class in the timeline
  (`priority <declared>/<effective>`).
- **The batch ends before the last one-page report.** The demo fails with exit
  code 1 and names the jobs that were still running. The isolation was not shown:
  rerun with fewer `--small-reports` or a larger `--invoices` on a less loaded
  host.
- **A template, owner or source error.** `TEMPLATE_NOT_FOUND`,
  `TEMPLATE_INVALID`, `TEMPLATE_SOURCE_UNAVAILABLE` or an owner mismatch: check
  that the example's `templates/` copies exist, that their `template.yaml`
  declares `owner: dev-consumer` and version `1.0.0`, and that the
  `--template-source` is the root the composition mounts. The message names the
  template, the version, the owner and the directory the example published to.
  A source that still holds an older `invoice-batch` 1.0.0 with different bytes is
  refused by design; clear it or publish under a new version.
- **The composition runs from another checkout.** The template source is a host
  directory that the composition mounts, so the example must publish to *that*
  checkout's source: pass `--template-source <composition-checkout>/.template-source`
  (and the matching `--batch-template-dir` / `--small-template-dir` when the
  packages differ).
- **`OUTPUT_LIMIT_EXCEEDED` or a merge-worker memory failure at the default.**
  The document crossed the composition's capacity or the merge worker ran out of
  memory. Retry with `--invoices 3000`; if the default has to change, it is a
  governed change to the example, not a local edit.
- **The API is unreachable.** The example prints the composition command and the
  endpoint hint; do not guess a port — read the endpoint the Aspire dashboard
  shows for the `api` resource.
- **Host load moves the measured seconds.** The assertion is order and terminal
  status, never a wall-clock bound; the timeline reports the observed times.
- **Old results.** A PDF of the same name in `output/` is overwritten and the
  example prints that it did; the data files in `data/` are overwritten by the
  next run and are never deleted by the example.
