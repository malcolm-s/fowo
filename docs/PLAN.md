# Project plan

Status: first release built and checked, 20 December 2026. Family browsing added, 28 December 2026.

## 1. Goal

fowo is a read-only plant species viewer. A person imports a Darwin Core Archive with one command. The importer checks the archive and stores it in a SQLite database. A website reads only that database. A visitor can find a taxon and view the facts that the archive gives about it. A taxon (plural: taxa) is a named group at any rank, such as a species, a genus, or a family.

The first release is complete when:

- One command imports a valid taxon-core archive and prints a clear summary.
- A visitor can browse or search by scientific or common name and open a species page.
- All page content comes from the imported database. The website makes no external data calls.
- A bad archive gives a useful error and leaves the current data unchanged.
- A new developer can build, test, and run the project without extra services or a front-end toolchain.

## 2. Scope

### First release

- One dataset per database. A new import replaces the current dataset.
- Taxon-core archives. Each core row becomes one taxon page, including synonyms.
- Core fields for name, rank, status, accepted name, and classification.
- Extension rows for descriptions, common names, distribution, references, media, and other data.
- Dataset title, creators, publication date, and rights from the archive metadata, when present.
- A home page with dataset details and counts.
- A browse and search page for taxa.
- A taxon page with links to accepted names and a 404 page for unknown taxa.
- Clear states for a missing database, an empty database, and a failed import.

### Not in the first release

- Occurrence-core archives.
- Maps, embedded images, or charts.
- Editing, accounts, or an import form in the browser.
- Merging several archives into one dataset.
- Live calls to external services at runtime.
- A JSON API.
- Hosting or deployment setup. We can choose that when the site is ready to publish.

Occurrence-core archives need a separate design. See feature L1 in [FEATURES.md](FEATURES.md).

## 3. Key decisions

| Area | Choice | Reason |
| --- | --- | --- |
| Language and runtime | F# on .NET 10 (long-term support) | Supported until November 2028. One toolchain for the importer, website, and tests. |
| Archive type first | Taxon core | One row maps naturally to one page. It is the right shape for species information. |
| Database | SQLite in one file, through `Microsoft.Data.Sqlite` 10.0.16 | No database server to run. The data file is easy to copy and back up. |
| Website | ASP.NET Core with Giraffe 8.3.0 and Giraffe.ViewEngine 1.4.0 | Server-rendered HTML. Giraffe is active and current. No Node.js or browser build step is needed. |
| Delimited text | CsvHelper 34.1.0 | Handles quoting, embedded line breaks, and encoding correctly. |
| Data access | Explicit SQL in one core project | Simple to inspect and test. No ORM, migrations framework, or repository layer. |
| Tests | xUnit 2.9.3 | Mainstream .NET tooling. Tests use real fixture archives and temporary SQLite files. |

The .NET SDK version is pinned to 10.0.405 in `global.json`. Package versions are pinned in the project files.

## 4. Architecture

```text
src/
  Fowo.Core/      Domain types, archive reader, import, database schema, read queries
  Fowo.Import/    Command-line tool
  Fowo.Web/       Web routes, HTML views, one stylesheet
tests/
  Fowo.Tests/     Automated tests and test archives
docs/
  PLAN.md, FEATURES.md, DATA.md
```

| Part | Owns | Must not contain |
| --- | --- | --- |
| `Fowo.Core` | Archive parsing, validation, import, database access, read queries | Console or web code |
| `Fowo.Import` | Arguments, exit codes, console output | Parsing rules or SQL |
| `Fowo.Web` | Routes, HTML, CSS, page-level errors | Archive parsing or database writes |
| `Fowo.Tests` | Fixtures and tests for Core behavior and HTML output | Production code |

`Fowo.Import` and `Fowo.Web` both use `Fowo.Core`. They do not use each other. There is no general repository layer, plugin system, or dependency injection beyond what ASP.NET Core needs.

### Data flow

1. The import command reads `meta.xml`, checks the archive shape, and streams each data file.
2. The importer writes all data in one SQLite transaction. If any fatal error occurs, it rolls back. The previous dataset stays intact.
3. The website opens the database read-only for each request. It does not keep a copy of the dataset in memory.
4. A server-side view turns the query result into HTML. There is no client-side application.

SQLite runs in write-ahead log mode. The site can keep reading while an import runs. A request sees either the old dataset or the fully committed new one. Only one import can run at a time.

### Defaults and configuration

- Database path: `data/plants.db` for both tools.
- Import override: `--database <path>`.
- Web override: environment variable `FOWO_DB`.
- The database files are ignored by Git. Test archives are kept in the repository.

## 5. Data model at a glance

```text
dataset            one row: title, creators, rights, source archive, import time
taxa               one row per taxon page: keys, names, status, classification
vernacular_names   common names, used for search and display
taxon_facts        other core fields and extension rows, grouped by section
```

- Every taxon in the core gets a page, including synonyms.
- A page URL uses a URL-safe key derived from the taxon's source key, not from row order or a database number.
- Values are shown as the archive gives them, with surrounding spaces removed. The tool does not correct names or decide which name is correct.
- Links in the data are stored as text. The site shows safe `http` and `https` values as links. It never fetches them.
- [DATA.md](DATA.md) gives the full mapping and rules.

## 6. Milestones

Each milestone ends with checks that do not need code reading. After each one, I update the status in [FEATURES.md](FEATURES.md) and add a short "Try it" section to this README with commands and expected results.

### M0. Foundation (done)

Work: install and pin the .NET 10 SDK, create the solution and four projects, add package references at current stable versions, add `.gitignore`, start the web app with a setup page, and add the import command help.

Exit checks:

- `dotnet build` and `dotnet test` succeed.
- The web app starts and shows a clear "no data yet" page when no database exists.
- The import tool shows help for the `import` command.

### M1. Import one archive (done)

Work: build the test archive, archive reader, validation, schema, transactional import, summary output, and automated tests for success and failure.

Exit checks:

- The test archive imports with the counts in feature F1.
- Each listed bad archive is rejected with a useful message and exit status 1.
- A failed re-import leaves the old dataset unchanged.
- All F1 acceptance checks pass.

### M2. Read-only site (done)

Work: add read queries, the home page, a browse list, the taxon page, the 404 page, and the first stylesheet. Search is added in M3.

Exit checks:

- F2 and F4 acceptance checks pass for the test archive, using direct links and the browse list.
- A re-import appears after a page refresh, without a site restart.
- Pages contain no external assets.

### M3. Search and finish (done)

Work: add search, the header search form, all empty states, section limits, the mobile pass, and tests for escaping and edge cases.

Exit checks:

- All F1 to F4 acceptance checks pass.
- Automated checks cover paging, sorting, accent and case folding, bad page numbers, and unsafe imported text.
- A manual pass at narrow and wide window sizes finds no unreadable page.

### M4. Real-archive check (done)

Work: import a small real plant checklist, inspect pages, fix gaps, and record the results. The chosen archive is the "Checklist of the Vascular Plants of the Republic of Guinea" (CC BY 4.0). It has about 5,400 taxa in a taxon core with Distribution and Occurrence extensions. [DATA.md](DATA.md#9-real-archive-for-the-first-check) gives the details.

Exit checks:

- The real archive imports, and the home page shows its title, creators, and license.
- Spot checks cover an accepted species, a synonym linked to its accepted name, a taxon with distribution data, and a taxon with no extra sections.
- Import time, database size, and warning count are recorded.
- Any defect found gets a test before it is fixed.
- Known limits go into the README.

Result on 20 December 2026: the archive imported in 1.6 seconds into an 8.0 MB database, with 5,402 taxa, 1,216 linked synonyms, 198 families, 14,436 extension rows, and 8 skipped-row warnings. Spot checks passed. The README records the results and the two fixes found during the check.

### M5. Browse by family (done)

Work: add a family list, a family page grouped by genus, family links from taxon pages, navigation links, tests, and document updates.

Exit checks:

- F5 acceptance checks pass.
- The README records the test archive pages and the real archive checks.
- `dotnet build`, `dotnet fantomas --check src tests`, `dotnet fsharplint lint --lint-config fsharplint.json Fowo.slnx`, and `dotnet test` pass.

Result on 28 December 2026: family browsing works on the test archive and on the Guinea archive. The site shows 198 families, and `/families/ACANTHACEAE` shows 122 taxa in 42 genera. All 30 tests pass.

## 7. How we will review the work

You do not need to read F# code. The documents are the contract:

- [FEATURES.md](FEATURES.md) states what each feature does and the checks it must pass.
- [DATA.md](DATA.md) states which archive data is used, displayed, stored, skipped, or rejected.
- At each milestone, the README gives exact commands and what you should see.

If behavior must change, I update the documents with the change. A feature is marked Done only after its acceptance checks pass.

## 8. Defaults I will use unless you say otherwise

- Taxon-core archives only. Occurrence-core archives are rejected with a clear message. You said occurrence cores are not needed now.
- No browser import form. Imports run from the command line.
- The Guinea checklist was the first real archive. Its results are in the README.
- No hosting setup in this release. We can add it when you are ready to publish the site.

## 9. Risks and responses

| Risk | Response |
| --- | --- |
| Real archives use different `meta.xml` layouts, encodings, or delimiters. | Follow the Darwin Core text rules, test a real archive in M4, and turn each defect into a fixture test. Reject unsupported shapes with a clear message. |
| An extension has very many rows for one taxon. | Store all rows, show the first 20 per section on the page, and state how many more are stored. |
| A large archive is slow or uses too much memory. | Stream rows, insert in batches inside one transaction, and paginate queries. Measure on a real archive before setting a speed target. |
| Import and web requests overlap. | Use SQLite write-ahead log mode, one import transaction, and read-only web connections. Test a read during an import. |
| Taxonomic status is inconsistent across archives. | Show the archive values as given. Link an accepted name only by its identifier, not by guessing from names. |
| You cannot review F# code. | Use feature checks, data rules, command output, and the running site as the review surface. Keep libraries mainstream and the layers thin. |

## 10. Later work

These items are not planned in detail yet:

- Occurrence-core archives and species pages built from observations.
- A full taxonomic tree. Family browsing is now in F5.
- Distribution maps or embedded images.
- More than one dataset in a database.
- A browser import form or an API.
- Hosting and deployment.

We can pick from this list after the first release.
