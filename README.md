# fowo

A small F# website for viewing plant species from Darwin Core Archive files.

A Darwin Core Archive is a ZIP file with a table of taxa and a description of its columns. The project has two parts. An import command fills a SQLite database from an archive. A website reads that database and shows species pages.

The website reads the database only. It never reads the ZIP file and never changes the data.

## Status

First release built and checked on 20 December 2026. Family browsing was added on 28 December 2026. The site supports archives with a **taxon core**: one row per taxon. Archives with an **occurrence core**: one row per observation, are rejected with a clear message. Occurrence-core support stays in later work.

The automated checks pass: 30 tests cover import, rejected archives, rollback, concurrency, search, paging, family browsing, section limits, escaping, and HTML output.

## Requirements

- .NET 10 SDK. The version is pinned in `global.json` (10.0.405, or a later 10.0 feature band).

No database server, Node.js, or browser build step is needed.

## Documents

- [Project plan](docs/PLAN.md): scope, design, milestones, and risks.
- [Feature outlines](docs/FEATURES.md): what each feature must do and how to check it.
- [Data and import rules](docs/DATA.md): Darwin Core mapping, database shape, and validation.

## Shape

```text
archive.zip  ->  Fowo.Import  ->  plants.db  ->  Fowo.Web  ->  browser
```

The default database path is `data/plants.db` in the repository root. The database files are ignored by Git.

## Try it

### 1. Build and run the checks

```bash
dotnet tool restore
dotnet build
dotnet fantomas --check src tests
dotnet fsharplint lint --lint-config fsharplint.json Fowo.slnx
dotnet test
```

The build treats compiler warnings as errors. Fantomas checks F# formatting. FSharpLint checks the rules in `fsharplint.json`, which keeps the default rules and turns off four suggestions that do not fit this project. All checks pass. GitHub Actions runs them on every push to any branch.

To fix formatting, run `dotnet fantomas src tests`.

### 2. Import the test archive

```bash
dotnet run --project src/Fowo.Import -- import tests/fixtures/tiny-plants.zip
```

Expected output (the time is the real import time in UTC):

```text
Imported tiny-plants.zip into data/plants.db
  Taxa: 4
  Linked synonyms: 1
  Common names: 2
  Extension rows: 6
  Warnings: 1
  Imported at: 2026-12-20 12:00 UTC

Warning: distribution.txt row 2: core ID 'missing' is not in the core; the row was skipped.
```

- Add `--database path/to/plants.db` to use another database file.
- Run the command again to replace the dataset. The counts stay the same; they do not double.
- A bad archive prints `Import failed.`, the reason, and `No data was changed.` The exit status is `1`.
- Bad command-line arguments print usage and give exit status `2`.
- `dotnet run --project src/Fowo.Import -- --help` shows the usage and exits with status `0`.

### 3. Start the website

```bash
dotnet run --project src/Fowo.Web
```

Open <http://localhost:5000>. To use another database file:

```bash
FOWO_DB=path/to/plants.db dotnet run --project src/Fowo.Web
```

With the test archive loaded, check these pages:

- Home: title "Tiny plant checklist", creator "Test Botanist", rights "CC0 1.0", source archive `tiny-plants.zip`, and counts 4 taxa, 1 family, 2 common names.
- `/species`: four taxa in this order: *Quercus castaneifolia*, *Quercus pedunculiflora*, *Quercus petraea*, *Quercus robur*.
- `/species?q=querc`: all four taxa.
- `/species?q=oak`: only *Quercus robur*, once. `q=PEDUNC` returns *Quercus robur* through its common name, and *Quercus pedunculiflora* through its scientific name.
- `/species?q=zzzz`: a "no taxa match" message, the filled search box, and a link to browse all taxa.
- `/species/taxon-3a-1`: *Quercus robur* with Classification, Common names, Description, Distribution, References, and Media links. The media item is a link, not an embedded image.
- `/species/taxon-3a-2`: *Quercus pedunculiflora* with a notice that links to *Quercus robur*.
- `/species/taxon-3a-4`: *Quercus castaneifolia* with a notice that names `taxon:missing` and says it is not in this dataset.
- `/families`: the family Fagaceae, with 4 taxa.
- `/families/Fagaceae`: Fagaceae with "4 taxa in 1 genus", the genus Quercus, and links to the four taxa.
- On `/species/taxon-3a-1`, the Family value Fagaceae links to `/families/Fagaceae`.
- `/families/nope`: a 404 family page with a link to browse all families.
- `/species/nope`: a 404 page with the search form and a browse link.

Other states:

- With no database file, the site shows a setup page with the import command to run.
- With a corrupt database, or a database with a different schema version, the site shows a plain "database cannot be used" page and keeps running. The server log holds the details.
- Importing another archive while the site runs is visible after a page refresh, with no restart.
- The HTML loads only `/site.css`. It loads no external scripts, stylesheets, fonts, or images.

## Real archive check

On 20 December 2026, the first release was checked with the [Checklist of the Vascular Plants of the Republic of Guinea](https://ipt.gbif.org/resource?r=cvprepguinea), version 1.5 (CC BY 4.0). The archive was downloaded for the check and is not in the repository.

Import command:

```bash
dotnet run --project src/Fowo.Import -- import path/to/guinea.zip --database path/to/guinea.db
```

| Result | Value |
| --- | --- |
| Import time | 1.6 seconds |
| Database size | 8.0 MB |
| Taxa | 5,402 |
| Linked synonyms | 1,216 |
| Families | 198 |
| Common names | 0 (the archive has no common names) |
| Extension rows | 14,436 |
| Warnings | 8 (Occurrence rows whose core ID is not in the core; the rows are skipped) |

Checks on the running site:

- Home shows the title, creators "George Gosline (Royal Botanic Gardens, Kew)", publication date 2022-07-15, rights "This work is licensed under a Creative Commons Attribution (CC-BY) 4.0 License.", and the counts above.
- `/species/7874` (*Acroceras zizanioides*): accepted species with Distribution and Occurrence sections.
- `/species/166084` (*Afrosersalisia cerasifera*): synonym whose notice links to `/species/28645` (*Synsepalum cerasiferum*).
- `/species/179117` (*Acalypha marginata*): accepted species with no Distribution or Occurrence sections. It shows Classification and the extra core fields under Taxon.
- `/species?q=aubrev` finds 39 taxa, including names with "Aubrév." (search ignores accents).
- `/species?q=Synsepalum` finds 5 accepted taxa.
- `/families` shows 198 families.
- `/families/ACANTHACEAE` shows "122 taxa in 42 genera", with genus groups and links to the taxa.
- On `/species/37842` (*Acanthus guineensis*), the Family value links to `/families/ACANTHACEAE`.

The real archive uses tab-separated files with no quote character, an Occurrence extension under a taxon core, and metadata referenced from `meta.xml`. The check led to two fixes: show the creator's organization with the individual name, and keep punctuation attached in rights text. Both fixes have automated tests.

## Known limits

- Taxon-core archives only. An Occurrence row type is allowed only as an extension under a taxon core.
- One dataset per database. The last good import replaces the current dataset.
- Imports run from the command line. There is no browser import form.
- Supported archive encodings are UTF-8, UTF-16, US-ASCII, and ISO-8859-1. Supported line endings are LF, CRLF, and CR. Other settings are rejected with a clear message.
- The site shows the archive's names as given. It does not reconcile names or decide which name is correct.
- Family pages show all taxa for the family on one page. There is no paging on family pages yet.
- No maps, embedded images, taxonomy tree, JSON API, or hosting setup in this release.
