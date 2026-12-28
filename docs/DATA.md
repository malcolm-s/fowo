# Data and import rules

This document is the reference for the importer and the database. It describes behavior, not code.

Reference: [Darwin Core text guide](https://dwc.tdwg.org/text/), version 2026-10-13. The guide defines `meta.xml`, core files, extensions, and the delimited text rules.

## 1. Terms

- **Darwin Core Archive (DwC-A)**: a ZIP file with a `meta.xml` file, optional metadata, and one or more delimited data files.
- **Core**: the main table. In a taxon-core archive, each row is one taxon.
- **Extension**: a table linked to the core, with zero or more rows per core row. Descriptions, common names, distribution, and media are common extensions.
- **Row type**: the URI in `meta.xml` that says what one row means, such as `http://rs.tdwg.org/dwc/terms/Taxon`.
- **Core ID**: the value in the core `<id>` column. Extensions point to it with their `<coreid>` column.
- **Taxon ID**: the public key for a taxon, from the `taxonID` field. Other taxa point to it with `acceptedNameUsageID`. It is not always the same column as the core ID.
- **Common name**: a vernacular name from the core `vernacularName` field or from a VernacularName extension row.

## 2. Input archive

The first release accepts an archive when all of these are true:

- It is a valid ZIP file with `meta.xml` at the archive root.
- `meta.xml` describes exactly one core with a row type ending in `/Taxon`.
- Each core or extension has exactly one local data file inside the ZIP. File locations are relative paths. Web addresses and multiple files per table are rejected.
- Each data file is delimited text that follows its `meta.xml` settings.

`meta.xml` settings used by the importer:

| Setting | Default when absent | Handling |
| --- | --- | --- |
| `encoding` | UTF-8 | Decode strictly. Supported: UTF-8, UTF-16 (LE and BE), US-ASCII, and ISO-8859-1. An unknown encoding or invalid byte sequence rejects the import. |
| `fieldsTerminatedBy` | `,` | One character. `\t` means tab. |
| `linesTerminatedBy` | `\n` | One line ending: `\n`, `\r\n`, or `\r`. Other values are rejected. |
| `fieldsEnclosedBy` | `"` | One character, or empty for no quoting. |
| `ignoreHeaderLines` | 0 | Number of lines skipped before the first data row. |
| `rowType` | required | URI that names the row type. The last part of the URI gives the section name. |
| `files/location` | required | Path relative to the archive root. |
| `id`, `coreid` | see below | Column index of the core key or extension foreign key. |
| `field/@index` | none | Column index, starting at 0. |
| `field/@default` | none | Used when the indexed cell is empty. A field with no index and a default is a constant for every row. |
| `field/@vocabulary` | none | Not used. |

Columns are mapped by index, never by header text. A header row may exist, but it is skipped only when `ignoreHeaderLines` says so. Fields with no index and no default are ignored.

Not supported in the first release: remote data files, more than one file per core or extension, inner files that are compressed again (such as `.txt.gz`), and occurrence-core archives.

Metadata is optional. The importer reads the local file named by the `<archive metadata="...">` attribute when it points inside the ZIP. If the attribute is absent, it tries `eml.xml` at the archive root. A web address for metadata is not fetched. The importer reads the dataset title, creators, publication date, and rights statement. For a creator, the individual name and organization name are shown together when both are present. Multiple creators are separated by semicolons. A missing or unreadable metadata file gives a warning and does not stop the import. The title falls back to the archive file name.

## 3. Taxon core mapping

Values are trimmed of leading and trailing spaces. Inner spaces and line breaks are kept. An empty value means absent. `meta.xml` defaults fill empty or missing cells before this step.

| Use | Darwin Core term | Rule |
| --- | --- | --- |
| Core key | `<id>` column | Required. Must be non-empty and unique. Extensions join to this value. |
| Page key | `taxonID` | Use the field value when it is present and non-empty. Otherwise use the core key. Must be unique. |
| Name | `scientificName` | Required, mapped, and non-empty. |
| Authorship | `scientificNameAuthorship` | Optional. |
| Rank | `taxonRank` | Optional. Shown as given, for example `species` or `SPECIES`. |
| Status | `taxonomicStatus` | Optional. Shown as given. |
| Accepted ID | `acceptedNameUsageID` | Optional. Links to the page key of another taxon. |
| Accepted literal | `acceptedNameUsage` | Optional. Shown only when the accepted ID is absent or has no target in the archive. |
| Classification | `kingdom`, `phylum`, `class`, `order`, `family`, `genus` | Optional. Each becomes one stored value. Missing ranks are absent. |
| Common name | `vernacularName` | Optional. Goes to the common-name list and the search index. |
| Every other field | any term | Kept as a fact under the section "Taxon", in archive column order. |

Terms are recognized by the last part of the term URI, so `http`, `https`, and other namespaces with the same local name behave the same way. A declared field with no column and no default is ignored. A declared field with a default is still stored using that value.

A taxon page can link to an accepted name in two ways:

1. If `acceptedNameUsageID` matches the page key of another taxon, the page links to it.
2. If the ID has no match, or is absent, a non-empty `acceptedNameUsage` value is shown as text and marked as not in this dataset.

The importer does not infer a synonym from the status text. A taxon with status `SYNONYM` and no accepted-name reference is shown with its status but no accepted-name notice. A reference from a taxon to itself is ignored.

## 4. Extensions

Each extension row joins to the core when its `<coreid>` value equals a core key from the `<id>` column. The extension `<coreid>` element is required. It is not the same thing as a `taxonID` field inside the extension row.

| Row type, last URI part | Page section | Notes |
| --- | --- | --- |
| `Description` | Description | Each row is one block. |
| `Distribution` | Distribution | Each row is one block. |
| `VernacularName` | Common names | Also adds names to the search index. |
| `Reference` | References | Each row is one block. |
| `Multimedia` | Media links | Web addresses become links. Images are not embedded. |
| Any other | Other sections, under a heading made from the row type | Example: an `Occurrence` extension under a taxon core appears as "Occurrence". |

For each extension row:

- All declared fields become field name and value pairs, except the `<coreid>` column, which is not shown.
- Empty values and fields with no index and no default are left out.
- Field labels are made from the last part of the term URI. They are turned into readable words for display. The original term is not changed.
- Rows keep their order from the archive files. On the page, known sections follow the order in feature F4 and other sections are sorted by heading.
- If an extension row has no core key, or its key does not match a core row, the importer skips that row and counts a warning.
- Multiple rows for one taxon are expected and are kept.
- Common names come from the core `vernacularName` first, then VernacularName extension rows in file order. A common name with different use of case or accents counts once per taxon in the common-name count and search index. Display rows are kept as given in section order.
- Each section shows at most 20 rows on a page. The rest stay in the database, and the page states how many more there are.

Unknown extension row types are imported as facts. They are not rejected. The importer does not need a built-in schema for each extension.

## 5. Validation and outcomes

### Fatal errors

A fatal error stops the import, rolls back the transaction, prints the reason, and makes no data change.

| Situation | Example message content |
| --- | --- |
| File missing or not a ZIP | The path, or that the file is not a ZIP archive. |
| `meta.xml` missing or invalid XML | File name and line when known. |
| Core missing, or core row type is not Taxon | The row type found. An Occurrence core gets a message that it is not supported yet. |
| Core or extension data file missing, remote, or split over several files | The table name and the location value. |
| Encoding, delimiter, or quote setting not supported | File name and option. |
| Core ID column or scientificName mapping missing | File name and missing item. |
| Duplicate core key or duplicate page key | First and second row numbers, and the key. |
| Empty core key, page key, or scientificName | File name and row number. |
| Malformed delimited row, such as an unclosed quote or too few columns for the highest column named in `meta.xml` | File name and row or line number. |
| No taxa in the core | File name and the fact that the archive has no taxa. |
| Another import is already running on the same database | That the database is busy. |

A row may have more columns than `meta.xml` declares. Extra columns are ignored. Blank lines are ignored.

### Warnings

A warning does not stop the import. Warnings are counted and summarized.

| Situation | Handling |
| --- | --- |
| Metadata missing, remote, or unreadable | Import with the archive file name as title. |
| Extension row missing a core key, or with a key not found in the core | Skip the row and count it. |
| Extension declares a column that no row contains | Store nothing for that column. |

### Exit status

| Status | Meaning |
| --- | --- |
| 0 | Import succeeded. |
| 1 | Archive rejected or import failed. |
| 2 | Command line usage error. |

## 6. Database shape

SQLite stores four tables and a schema version number.

```text
dataset            one row per database
taxa               one row per taxon page
vernacular_names   one row per distinct folded common name per taxon
taxon_facts        other core fields and all extension rows, as label and value pairs
```

- `dataset`: title, creators, publication date, rights text, source archive file name, import time, and summary counts.
- `taxa`: integer primary key, core key, page key, URL key, name, authorship, rank, status, accepted-name fields, classification fields, folded scientific name for sorting, folded search text. Core key, page key, and URL key are unique.
- `vernacular_names`: taxon, displayed name, folded name. Used for common-name search and counts.
- `taxon_facts`: taxon, section, row number within the section, field label, value. The core extras use section `Taxon` and row 0. Extension rows keep their file order.
- A schema version is stored with the database. The web app refuses a different version with the plain error page described in F2.

Indexes cover page key, URL key, folded scientific name, family, common-name lookup, and fact lookup by taxon and section.

Search folding means: normalize Unicode accents, remove the accent marks, and lower-case the text. For example, `Café` and `cafe` have the same folded form. Matching uses a substring test on the folded text. Search text contains the scientific name and all common names only.

The website opens the database read-only. It never creates tables or changes rows. It opens a connection for each request and closes it when the response is built. This is why a completed import is visible after a refresh without a restart.

### Re-import and concurrency

- An import replaces the whole dataset in one transaction: clear the old rows, write the new rows, commit. A fatal error rolls back. Old rows then stay as they were.
- SQLite runs in write-ahead log mode. Readers keep their current view during an import and see the new dataset after commit.
- Only one import writes at a time. A second import gets a busy error after a short wait.
- Importing an archive with a different schema version rebuilds the tables inside the same transaction.
- The importer inserts rows in batches to keep memory use bounded while it streams large files.

## 7. Deliberate limits

- No name reconciliation. The tool shows the archive's names as given and never decides which name is correct.
- No taxonomy tree. Classification fields are shown, and family pages group taxa by the stored `family` and `genus` values. Parent IDs are only kept as facts.
- No fetching of remote data, images, metadata, or vocabularies.
- Encodings other than UTF-8, UTF-16, US-ASCII, and ISO-8859-1 are rejected. Line endings other than LF, CRLF, and CR are rejected.
- No occurrence-core import in the first release. An Occurrence row type is allowed only as an extension under a taxon core.
- No merging of several archives. The last good import wins.
- No raw archive files are stored in the database. Only parsed values are stored.

## 8. Test archive

`tests/fixtures/tiny-plants.zip` is the main fixture. Tests also build small archives in temporary folders for error and safety cases; those are not committed.

The main fixture has a taxon core, a metadata file, and these rows.

| Core ID | Taxon ID | Name | Authorship | Status | Notes |
| --- | --- | --- | --- | --- | --- |
| `t1` | `taxon:1` | Quercus robur | L. | accepted | Family Fagaceae, genus Quercus, core common name English oak. Extensions: 2 Description, 1 Distribution, 1 VernacularName, 1 Reference, 1 Multimedia. |
| `t2` | `taxon:2` | Quercus pedunculiflora | K.Koch | synonym | Accepted-name ID `taxon:1`. Family Fagaceae, genus Quercus. No extensions. |
| `t3` | `taxon:3` | Quercus petraea | (Matt.) Liebl. | accepted | Family Fagaceae, genus Quercus. No extensions and no common name. |
| `t4` | `taxon:4` | Quercus castaneifolia | C.A.Mey. | synonym | Accepted-name ID `taxon:missing`. Family Fagaceae, genus Quercus. No extensions. |

Extension rows for `t1`:

- Description: two rows, one type `general` and one type `habitat`.
- Distribution: country code `NL`, establishment means `native`.
- VernacularName: `Pedunculate oak`, language `en`.
- Reference: one citation and a reference URL.
- Multimedia: title `English oak`, identifier `https://example.org/oak.jpg`, format `image/jpeg`.

One extra Distribution row points to core ID `missing`. It is skipped and produces the one warning.

Archive settings and metadata:

- `meta.xml` uses tabs, UTF-8, quoted fields, and one ignored header line for each file.
- Terms use standard Darwin Core URIs. The file names differ from the table row types, so mapping must come from `meta.xml`.
- `eml.xml` has the title "Tiny plant checklist", creator "Test Botanist", and rights "CC0 1.0".

Expected import counts: 4 taxa, 1 linked synonym, 2 common names, 6 imported extension rows, 1 warning.

## 9. Real archive for the first check

For milestone M4, use [Checklist of the Vascular Plants of the Republic of Guinea](https://ipt.gbif.org/resource?r=cvprepguinea), version 1.5, hosted on the GBIF Integrated Publishing Toolkit. The data file was downloaded on 20 December 2026. The license is CC BY 4.0.

| Property | Value |
| --- | --- |
| Archive size | About 330 KB |
| Core | Taxon, 5,402 data rows |
| Extensions | Distribution (10,419 rows), Occurrence (4,025 rows) |
| Core file | Tab-separated, UTF-8, no quote character, one header line |
| Core keys | `<id>` column and a separate `taxonID` field |
| Metadata | `eml.xml`, named by the `metadata` attribute |

This archive is useful because it exercises a separate core ID and taxon ID, an Occurrence extension under a taxon core, tab separators with no quote character, and metadata referenced from `meta.xml`. Its creators and license must stay visible on the site.

Do not commit the archive to the repository. Download it for the check and record the import results in the README.

### Check results, 20 December 2026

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

Spot checks:

- `/species/7874` (*Acroceras zizanioides*): accepted species with Distribution and Occurrence sections.
- `/species/166084` (*Afrosersalisia cerasifera*): synonym whose notice links to `/species/28645` (*Synsepalum cerasiferum*).
- `/species/179117` (*Acalypha marginata*): accepted species with no Distribution or Occurrence sections.
- `/species?q=aubrev` finds names with "Aubrév." (search ignores accents).

Two defects were fixed during the check, each with an automated test: creators now show the organization with the individual name, and punctuation in rights text stays attached. The README records the results.
