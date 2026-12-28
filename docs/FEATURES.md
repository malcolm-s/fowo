# Feature outlines

Status: first release built and checked, 20 December 2026. Family browsing added, 28 December 2026. F1 to F5 are Done.

These outlines are the review contract for fowo. Each feature says what a person can do and how we can check it without reading code. A feature is marked Done only when its acceptance checks pass. The automated checks run with `dotnet test` (30 tests).

A taxon (plural: taxa) is a named group at any rank: a species, a genus, a family, and so on. Each taxon in the database has its own page.

| ID | Feature | Release | Status |
| --- | --- | --- | --- |
| F1 | Import a Darwin Core Archive | First | Done |
| F2 | Start the site and see the dataset | First | Done |
| F3 | Browse and search taxa | First | Done |
| F4 | View a taxon page | First | Done |
| F5 | Browse by family | Next | Done |
| L1 | Import occurrence-core archives | Later | Not designed |

## F1. Import a Darwin Core Archive

**Goal.** A person turns a Darwin Core Archive file into a database that the website can read. A new import replaces the current dataset. A failed import changes nothing.

### Command

```bash
dotnet run --project src/Fowo.Import -- import path/to/archive.zip
dotnet run --project src/Fowo.Import -- import path/to/archive.zip --database path/to/plants.db
```

- Without `--database`, the target is `data/plants.db` in the current directory.
- The command creates missing parent directories and the database.
- `--help` shows usage and exit status `0`.
- Arguments the tool does not understand give a short usage message and exit status `2`.

### Output on success

```text
Imported tiny-plants.zip into data/plants.db
  Taxa: 4
  Linked synonyms: 1
  Common names: 2
  Extension rows: 6
  Warnings: 1
  Imported at: 2026-12-20 12:00 UTC
```

- The time is the real import time in UTC.
- "Taxa" is the number of taxon pages.
- "Linked synonyms" is the number of taxa whose accepted-name ID matches another taxon in the archive.
- "Common names" is the number of distinct common names, ignoring case and accents, per taxon.
- "Extension rows" is the number of extension rows stored.
- Warnings get a short explanation after the summary, with the file name and a row number or key when known. The first few examples are enough. The total must always be present.
- An import with no warnings omits the Warnings line.

### Rules

- The archive must follow the rules in [DATA.md](DATA.md).
- A rejected import prints `Import failed.` and the reason. The reason names the file and the row or line when known. The last line says `No data was changed.`
- Exit status is `0` on success and `1` when the archive is rejected.
- The importer makes no network calls. A file location that is a web address is rejected.
- The import runs in one transaction, so readers see the old dataset or the new one, never a mix.
- A second import of the same database fails with a clear "another import is running" message.

### Acceptance checks

1. Import the test archive into a fresh database. The summary shows 4 taxa, 1 linked synonym, 2 common names, 6 extension rows, and 1 warning. Exit status is 0.
2. Import the same archive again. The counts are the same, not doubled.
3. Reject each of these with exit status `1`, a specific reason, and `No data was changed.`:
   - a path that does not exist;
   - a file that is not a ZIP archive;
   - a ZIP without `meta.xml`;
   - an archive with an Occurrence core, with a message that says occurrence cores are not supported yet;
   - an archive with no taxa;
   - an archive with a duplicate core key or a duplicate page key;
   - an archive with a row that has too few columns for the columns named in `meta.xml`.
4. Import a bad archive over an existing good database. The error output says nothing changed. The home page and taxon counts still show the old dataset.
5. Import a good archive while the website is running. After the import commits, a page refresh shows the new title and counts without a site restart.
6. An archive without `eml.xml` still imports. The dataset title falls back to the archive file name. This is covered by an automated test.
7. A row with quoted separators, an embedded line break, or leading and trailing spaces is stored as the trimmed text with inner line breaks kept. This is covered by an automated test.

The test archive is described in [DATA.md](DATA.md#8-test-archive).

## F2. Start the site and see the dataset

**Goal.** A person starts one process and sees which dataset the site is showing, or learns how to import one.

### Command

```bash
dotnet run --project src/Fowo.Web
FOWO_DB=path/to/plants.db dotnet run --project src/Fowo.Web
```

Without `FOWO_DB`, the site reads `data/plants.db` in the directory it is started from.

### Home page

When a dataset is loaded, the home page shows:

- The dataset title, creators, publication date, and rights statement when the archive gives them.
- The source archive file name and the import time in UTC.
- Three counts: Taxa, Families, and Common names. Families counts distinct non-empty family values. Common names follows the F1 definition.
- Links to browse all taxa and browse families. F3 adds the search form.

Every page footer also shows the dataset title and import time.

### States

| State | What the visitor sees |
| --- | --- |
| No database file, or no dataset in it | A setup page that says no plant data is imported yet, with the exact import command to run. |
| A valid dataset | The home page. |
| A database that cannot be read or has a different schema version | A plain error page that says the database cannot be used and suggests re-importing. Server logs hold the details. No stack trace or internal file path is shown. |

### Acceptance checks

1. Start the site with no database. The setup page shows the import command and no error trace. Exit is clean when the server stops.
2. Import the test archive, then open the home page. It shows "Tiny plant checklist", source archive `tiny-plants.zip`, the import time, Test Botanist, CC0 1.0, and counts 4 taxa, 1 family, 2 common names.
3. Replace the dataset with a different archive. Refresh the home page. The title, counts, and import time update with no restart.
4. Corrupt the database file or give it an unknown schema version. The site shows the plain error page and still runs.
5. The HTML of every page references only local assets. No external script, stylesheet, font, or image is loaded.
6. With the network disabled, the home page and taxon pages still load. Outbound links in the data are not requested by the server.

## F3. Browse and search taxa

**Goal.** A visitor can find a taxon by browsing all names or by typing part of a scientific or common name.

### Routes

- `/species` lists all taxa.
- `/species?q=oak` searches.
- `/species?q=oak&page=2` moves between pages of results.

### Behavior

- The home page, browse and results page, and taxon pages share a search form. It sends a normal GET request to `/species`.
- Results are sorted by scientific name, ignoring case and accents. Ties sort by page key.
- Results show 25 per page, with Previous and Next links when needed.
- Each result shows the scientific name, authorship when present, rank and status when present, and up to two common names.
- A taxon appears once in the results, even when several common names match.
- Results include accepted names and synonyms. The status text tells them apart.
- Search matches any part of the scientific name or a common name. It ignores case and accents. It checks names only, not descriptions or other fields.
- `%` and `_` in the search text are ordinary characters, not wildcards.
- An empty or whitespace-only query shows the browse list.
- Surrounding spaces in the query are ignored.
- A non-numeric page number, zero, or a negative page number shows the first page. A page number past the end shows the last page.
- The results page shows the match count, for example "4 taxa", and keeps the search box filled.
- When nothing matches, the page says no taxa match the query and offers a link to browse all taxa.
- Search works without JavaScript.

### Acceptance checks

1. `/species` lists the four test taxa in this order: *Quercus castaneifolia*, *Quercus pedunculiflora*, *Quercus petraea*, *Quercus robur*.
2. `q=querc` returns all four. `q=oak` returns only *Quercus robur*, once. `q=PEDUNC` also returns *Quercus robur*, because "Pedunculate oak" is a common name. It also returns *Quercus pedunculiflora*, because its scientific name contains "pedunc".
3. `q=zzzz` shows the no-match message, a working search box, and a link to browse all taxa.
4. An automated test with more than 25 taxa shows 25 results on page 1, the rest on page 2, and keeps the query in the paging links.
5. Automated tests show that `cafe` matches `Café`, that `%` and `_` match only literal characters, and that bad page numbers return a valid page.
6. A search for a synonym returns its result. The link opens a page that names the accepted taxon.
7. All result links and controls work with the keyboard alone.

## F4. View a taxon page

**Goal.** A visitor sees what the archive says about one taxon on one readable page.

### URL and header

- Each taxon has a page at `/species/{key}`. The key is URL-safe, is derived from the taxon's source key, and does not depend on row order. A re-import keeps the same URL when the source keys stay the same.
- The top of the page shows the scientific name, authorship, rank, and status.
- The page also has links back to the home page and to all taxa. F3 adds the shared search form to the header.

### Accepted-name notice

- If a taxon has an accepted-name ID that matches another taxon in the archive, a notice at the top links to that taxon's page. The status text shown is the archive's status, not a label the site makes up.
- If the accepted-name target is not in the archive, the notice shows the literal accepted name when present, otherwise the accepted-name ID. It says the accepted name is not in this dataset and does not make a link.
- If there is no accepted-name reference, no notice appears.
- An accepted-name reference that points to the taxon itself is ignored.

### Page sections

Sections appear in this order, and only when they contain data:

1. **Classification.** One row for each present field: kingdom, phylum, class, order, family, genus. Missing ranks are left out, not shown as blanks. F5 makes the family value a link to its family page.
2. **Common names.** The core common name and names from VernacularName extension rows. Show language and country when the row has them.
3. **Description.** One block per Description row. Show the description text with its line breaks, plus the other fields in that row, such as type and language.
4. **Distribution.** One block per Distribution row. Show the non-empty fields as label and value pairs.
5. **References.** One block per Reference row. Web addresses in `http` or `https` form become links.
6. **Media links.** One block per Multimedia row. The item is a link with its title or identifier. Images are not embedded and are not loaded from the other site.
7. **Other sections.** Every other extension gets a heading made from its row type, for example "Occurrence". Extra core fields that are not shown elsewhere appear under "Taxon". Sections are ordered by heading.

Section rules:

- Field labels are readable versions of the Darwin Core term names, for example "countryCode" becomes "Country code".
- Empty fields are left out. A row with no values left is skipped.
- A section shows at most 20 rows. When more rows exist, a note says how many more are stored in the database. All rows remain in the database.
- Values are shown as given, with surrounding spaces removed. The site does not change names, numbers, or dates.
- A page with only the required name fields still reads as a complete page. Empty sections are not shown.

### Unknown taxon

An unknown or malformed page key gives an HTTP 404 page. The page says the taxon was not found and offers the search form and a link to browse all taxa.

### Acceptance checks

1. Open *Quercus robur* from the browse list. The page shows name, authorship L., rank species, and status accepted. Classification shows family Fagaceae and genus Quercus, and no empty ranks. It shows both common names, English oak and Pedunculate oak. It shows two Description blocks, Distribution with country code NL and establishment means native, one Reference, and one Media link to `https://example.org/oak.jpg`. The image URL is a link, not an embedded image.
2. Open *Quercus pedunculiflora*. The notice links to the *Quercus robur* page. The link works and lands on the taxon described in check 1.
3. Open *Quercus castaneifolia*. The notice names the missing accepted-name target `taxon:missing`, says it is not in this dataset, and has no link.
4. Open *Quercus petraea*. Only the name header and the present classification appear. There are no empty section headings. A direct request for an unknown key gives the 404 page.
5. Import a test archive whose description contains `<script>alert(1)</script>`, `<b>bold</b>`, and a `javascript:alert(1)` value. The characters appear as visible text. No script runs, no bold text is created, and the `javascript` value is not a link. This is covered by an automated test.
6. An automated test with 25 Description rows shows 20 blocks and a note that 5 more rows are stored.
7. Every page is readable at 360 pixels wide and at a wide desktop size. Text wraps, nothing scrolls sideways, and heading order is logical.

## Site-wide rules

These rules apply to every page:

- Text from the archive is always escaped. It is never treated as HTML.
- Only `http` and `https` web addresses become links. Each link opens without giving the other site access to the current page.
- The site loads no external scripts, stylesheets, fonts, or images. It does not call home or track visitors.
- Pages work without JavaScript.
- A missing optional value hides its field or section. The page never shows "null", "None", or an empty box.
- Error pages contain no stack trace, SQL, or server file path.

## F5. Browse by family

**Goal.** A visitor can browse a list of families and see all taxa in one family, grouped by genus.

### Routes

- `/families` lists all families.
- `/families/{key}` shows one family grouped by genus.

### Behavior

- The header navigation and the home page link to the family list.
- The family list includes one row for each distinct non-empty family value. It leaves out taxa with no family. Families are sorted by name, ignoring case and accents. Each row shows the family name and its taxon count.
- The family key uses the same URL-safe encoding as a taxon page key, applied to the family name. For example, `Fagaceae` uses `/families/Fagaceae`.
- A family page shows the family name, its taxon count, and its genus count.
- Taxa are grouped by their exact genus value. Groups are sorted by genus name, ignoring case and accents. Within a genus, taxa are sorted by scientific name, ignoring case and accents. Ties sort by page key.
- Taxa with no genus value appear in one group at the end, under the heading "No genus given".
- Each taxon item shows the same details as a browse result: name, authorship, rank and status when present, and up to two common names.
- On a taxon page, the Family value in Classification links to the family page when the taxon has a family.
- An unknown family key gives an HTTP 404 page that says the family was not found and offers a link to all families.
- A family page shows all taxa in the family on one page. It uses no JavaScript and works without it.

### Acceptance checks

1. With the test archive loaded, `/families` shows "1 family in this dataset", Fagaceae, and "4 taxa". The family name links to `/families/Fagaceae`.
2. `/families/Fagaceae` shows "4 taxa in 1 genus" and a Quercus group with the four test taxa in name order. Each taxon links to its page.
3. On `/species/taxon-3a-1`, the Family value Fagaceae links to `/families/Fagaceae`.
4. An automated test with three families and several genera shows the family list without empty family values. It shows groups in name order, taxa in name order inside each group, and the missing-genus group last.
5. Automated tests show a safe URL key for an accented family name, and escaped text with no script for a family name that has HTML characters.
6. A family page with no genus values shows the heading "No genus given".
7. An unknown family key gives a 404 page with a link to `/families`.
8. Family pages reference only local assets and load no external scripts, stylesheets, fonts, or images.

## L1. Import occurrence-core archives (later)

Some Darwin Core Archives have an occurrence core, with one row per observation instead of one row per taxon. The first release rejects those archives with a clear message. Supporting them needs its own design: how to group observations into taxon pages, what to do when names or IDs differ between rows, and which summaries to show for example counts or countries. This feature needs its own outline before work starts.
