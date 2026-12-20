module Fowo.Tests.ImportTests

open System
open System.Diagnostics
open System.IO
open System.Text.RegularExpressions
open Xunit
open Microsoft.Data.Sqlite
open Fowo.Core
open Fowo.Tests.TestHelpers

[<Fact>]
let ``The fixture imports with the expected counts`` () =
    withTempDir (fun dir ->
        let db = Path.Combine(dir, "plants.db")
        let summary = importOk fixtureArchive db
        Assert.Equal(4, summary.Taxa)
        Assert.Equal(1, summary.LinkedSynonyms)
        Assert.Equal(2, summary.CommonNames)
        Assert.Equal(6, summary.ExtensionRows)
        Assert.Equal(1, summary.WarningCount)
        Assert.Equal("tiny-plants.zip", summary.ArchiveName)

        Assert.Equal<string list>(
            [
                "distribution.txt row 2: core ID 'missing' is not in the core; the row was skipped."
            ],
            summary.Warnings
        )

        Assert.Matches(new Regex(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}$"), summary.ImportedAt)

        let text = Importer.formatSummary summary
        assertContains "Imported tiny-plants.zip into" text
        assertContains "  Taxa: 4" text
        assertContains "  Linked synonyms: 1" text
        assertContains "  Common names: 2" text
        assertContains "  Extension rows: 6" text
        assertContains "  Warnings: 1" text
        assertContains "  Imported at: " text

        assertContains
            "Warning: distribution.txt row 2: core ID 'missing' is not in the core; the row was skipped."
            text

        let info = getHomeReady db
        Assert.Equal("Tiny plant checklist", info.Title)
        Assert.Equal<Option<string>>(Some "Test Botanist", info.Creators)
        Assert.Equal<Option<string>>(Some "CC0 1.0", info.Rights)
        Assert.Equal<Option<string>>(None, info.PublicationDate)
        Assert.Equal("tiny-plants.zip", info.SourceArchive)
        Assert.Equal(4, info.TaxaCount)
        Assert.Equal(1, info.FamiliesCount)
        Assert.Equal(2, info.CommonNamesCount))

[<Fact>]
let ``A second import replaces the dataset and does not double the counts`` () =
    withTempDir (fun dir ->
        let db = Path.Combine(dir, "plants.db")
        importOk fixtureArchive db |> ignore
        let second = importOk fixtureArchive db
        Assert.Equal(4, second.Taxa)
        Assert.Equal(1, second.LinkedSynonyms)
        Assert.Equal(2, second.CommonNames)
        Assert.Equal(6, second.ExtensionRows)
        let info = getHomeReady db
        Assert.Equal(4, info.TaxaCount)
        Assert.Equal(1, info.FamiliesCount)
        Assert.Equal(2, info.CommonNamesCount)
        let browse = getBrowseReady db "" 1
        Assert.Equal(4, browse.Results.TotalCount))

[<Fact>]
let ``The command line prints the summary and uses exit statuses 0, 1 and 2`` () =
    withTempDir (fun dir ->
        let db = Path.Combine(dir, "plants.db")
        let code, out, err = runCli [ "import"; fixtureArchive; "--database"; db ]
        Assert.Equal(0, code)
        assertContains "Imported tiny-plants.zip into" out
        assertContains "  Taxa: 4" out
        assertContains "  Warnings: 1" out
        Assert.Equal("", err)

        let helpCode, helpOut, helpErr = runCli [ "--help" ]
        Assert.Equal(0, helpCode)
        assertContains "Usage:" helpOut
        Assert.Equal("", helpErr)

        let badCode, _, badErr = runCli [ "import"; fixtureArchive; "--bogus" ]
        Assert.Equal(2, badCode)
        assertContains "Unknown option" badErr
        assertContains "Usage:" badErr

        let missingCode, _, missingErr =
            runCli [ "import"; Path.Combine(dir, "nope.zip"); "--database"; db ]

        Assert.Equal(1, missingCode)
        assertContains "Import failed." missingErr
        assertContains "was not found" missingErr
        assertContains "No data was changed." missingErr)

type private BadArchive =
    {
        Name: string
        Archive: string -> string
        Expected: string
    }

let private rejectionCases: BadArchive list =
    [
        {
            Name = "not a ZIP archive"
            Archive =
                fun dir ->
                    let path = Path.Combine(dir, "not-a-zip.zip")
                    File.WriteAllText(path, "This is not a ZIP file.")
                    path
            Expected = "not a ZIP archive"
        }
        {
            Name = "ZIP without meta.xml"
            Archive =
                fun dir ->
                    let path = Path.Combine(dir, "no-meta.zip")
                    writeTextZip path [ "core.txt", "id\tscientificName\n" ]
                    path
            Expected = "no meta.xml"
        }
        {
            Name = "Occurrence core"
            Archive =
                fun dir ->
                    let path = Path.Combine(dir, "occurrence.zip")

                    let fields =
                        """<id index="0"/><field index="1" term="http://rs.tdwg.org/dwc/terms/scientificName"/>"""

                    let meta =
                        archiveXml None (coreTable "http://rs.tdwg.org/dwc/terms/Occurrence" "core.txt" fields) []

                    writeTextZip
                        path
                        [
                            "meta.xml", meta
                            "core.txt", tsv [ [ "id"; "scientificName" ]; [ "o1"; "Quercus robur" ] ]
                        ]

                    path
            Expected = "Occurrence cores are not supported yet"
        }
        {
            Name = "no taxa"
            Archive =
                fun dir ->
                    let path = Path.Combine(dir, "no-taxa.zip")

                    let meta =
                        archiveXml
                            None
                            (coreTable "http://rs.tdwg.org/dwc/terms/Taxon" "core.txt" standardCoreFields)
                            []

                    writeTextZip path [ "meta.xml", meta; "core.txt", tsv [ standardCoreHeader ] ]
                    path
            Expected = "no taxa"
        }
        {
            Name = "duplicate core key"
            Archive =
                fun dir ->
                    let rows =
                        [
                            standardCoreHeader
                            coreRow "t1" "taxon:1" "Quercus one" "" "" "" "" "" "" ""
                            coreRow "t1" "taxon:2" "Quercus two" "" "" "" "" "" "" ""
                        ]

                    writeSimpleArchive dir "duplicate-core.zip" rows
            Expected = "duplicate core key 't1' at rows 1 and 2"
        }
        {
            Name = "duplicate page key"
            Archive =
                fun dir ->
                    let rows =
                        [
                            standardCoreHeader
                            coreRow "t1" "taxon:1" "Quercus one" "" "" "" "" "" "" ""
                            coreRow "t2" "taxon:1" "Quercus two" "" "" "" "" "" "" ""
                        ]

                    writeSimpleArchive dir "duplicate-page.zip" rows
            Expected = "duplicate page key 'taxon:1' at rows 1 and 2"
        }
        {
            Name = "too few columns"
            Archive =
                fun dir ->
                    let path = Path.Combine(dir, "too-few.zip")

                    let meta =
                        archiveXml
                            None
                            (coreTable "http://rs.tdwg.org/dwc/terms/Taxon" "core.txt" standardCoreFields)
                            []

                    let content = tsv [ standardCoreHeader ] + "\"t1\"\t\"taxon:1\"\n"
                    writeTextZip path [ "meta.xml", meta; "core.txt", content ]
                    path
            Expected = "expected at least 10 columns"
        }
        {
            Name = "unclosed quote"
            Archive =
                fun dir ->
                    let path = Path.Combine(dir, "unclosed.zip")

                    let meta =
                        archiveXml
                            None
                            (coreTable "http://rs.tdwg.org/dwc/terms/Taxon" "core.txt" standardCoreFields)
                            []

                    let content =
                        tsv [ standardCoreHeader ] + "\"t1\"\t\"taxon:1\"\t\"Quercus unclosed\n"

                    writeTextZip path [ "meta.xml", meta; "core.txt", content ]
                    path
            Expected = "not valid delimited text"
        }
        {
            Name = "remote data file"
            Archive =
                fun dir ->
                    let path = Path.Combine(dir, "remote.zip")

                    let meta =
                        archiveXml
                            None
                            (coreTable
                                "http://rs.tdwg.org/dwc/terms/Taxon"
                                "https://example.org/core.txt"
                                standardCoreFields)
                            []

                    writeTextZip path [ "meta.xml", meta ]
                    path
            Expected = "Remote data files are not supported"
        }
    ]

[<Fact>]
let ``Each bad archive is rejected with a clear reason and exit status 1`` () =
    withTempDir (fun dir ->
        for case in rejectionCases do
            let path = case.Archive dir
            let db = Path.Combine(dir, (case.Name.Replace(" ", "-") + ".db"))
            let code, _, err = runCli [ "import"; path; "--database"; db ]
            Assert.Equal(1, code)
            assertContains "Import failed." err
            assertContains case.Expected err
            assertContains "No data was changed." err
            // A fresh database must not show a dataset after a failed import.
            match Read.getHome db with
            | NoData -> ()
            | other -> failwithf "%s: expected no data after failure, got %A" case.Name other)

[<Fact>]
let ``A failed re-import leaves the old dataset unchanged`` () =
    withTempDir (fun dir ->
        let db = loadFixture dir
        let before = getHomeReady db
        let browseBefore = getBrowseReady db "" 1
        // This archive is valid at the start and fails on its second core row,
        // after the transaction has already written rows.
        let badRows =
            [
                standardCoreHeader
                coreRow "t1" "taxon:1" "Quercus one" "" "" "" "" "" "" ""
                coreRow "t2" "taxon:1" "Quercus two" "" "" "" "" "" "" ""
            ]

        let badArchive = writeSimpleArchive dir "bad-over-good.zip" badRows
        let code, _, err = runCli [ "import"; badArchive; "--database"; db ]
        Assert.Equal(1, code)
        assertContains "Import failed." err
        assertContains "duplicate page key" err
        assertContains "No data was changed." err

        let after = getHomeReady db
        Assert.Equal(before.Title, after.Title)
        Assert.Equal(before.ImportedAt, after.ImportedAt)
        Assert.Equal(4, after.TaxaCount)
        Assert.Equal(1, after.FamiliesCount)
        Assert.Equal(2, after.CommonNamesCount)
        let browseAfter = getBrowseReady db "" 1
        Assert.Equal(4, browseAfter.Results.TotalCount)

        Assert.Equal<string list>(
            [
                "Quercus castaneifolia"
                "Quercus pedunculiflora"
                "Quercus petraea"
                "Quercus robur"
            ],
            browseAfter.Results.Items |> List.map (fun i -> i.ScientificName)
        )

        Assert.Equal<string list>(
            browseBefore.Results.Items |> List.map (fun i -> i.ScientificName),
            browseAfter.Results.Items |> List.map (fun i -> i.ScientificName)
        ))

[<Fact>]
let ``An archive without eml.xml imports and uses the file name as the title`` () =
    withTempDir (fun dir ->
        let rows =
            [
                standardCoreHeader
                coreRow "t1" "taxon:1" "Quercus robur" "L." "species" "accepted" "" "Fagaceae" "Quercus" ""
            ]

        let archive = writeSimpleArchive dir "no-eml.zip" rows
        let db = Path.Combine(dir, "no-eml.db")
        let summary = importOk archive db
        Assert.Equal(1, summary.Taxa)
        Assert.Equal(1, summary.WarningCount)
        assertContains "eml.xml" (String.concat " " summary.Warnings)
        let info = getHomeReady db
        Assert.Equal("no-eml.zip", info.Title)
        Assert.Equal<Option<string>>(None, info.Creators)
        Assert.Equal<Option<string>>(None, info.Rights))

[<Fact>]
let ``Quoted separators, line breaks and surrounding spaces are stored correctly`` () =
    withTempDir (fun dir ->
        let fields =
            standardCoreFields
            + """<field index="10" term="http://example.org/terms/habitatNote"/>"""

        let rows =
            [
                standardCoreHeader @ [ "habitatNote" ]
                coreRow "t1" "taxon:1" "Quercus robur" "L." "species" "accepted" "" "Fagaceae" "Quercus" ""
                @ [ "  A quoted\ttab and line\nbreak  " ]
            ]

        let meta =
            archiveXml None (coreTable "http://rs.tdwg.org/dwc/terms/Taxon" "core.txt" fields) []

        let archive = Path.Combine(dir, "quoting.zip")
        writeTextZip archive [ "meta.xml", meta; "core.txt", tsv rows ]
        let db = Path.Combine(dir, "quoting.db")
        let summary = importOk archive db
        Assert.Equal(1, summary.Taxa)
        let data = getTaxonReady db "taxon-3a-1"
        let taxon = data.Taxon.Value
        let section = taxon.OtherSections |> List.find (fun s -> s.Heading = "Taxon")

        let field =
            section.Rows |> List.head |> List.find (fun f -> f.Label = "Habitat note")

        Assert.Equal("A quoted\ttab and line\nbreak", field.Value))

[<Fact>]
let ``A second import fails with a busy message while another write is open`` () =
    withTempDir (fun dir ->
        let db = loadFixture dir
        let csb = SqliteConnectionStringBuilder()
        csb.DataSource <- db
        csb.Mode <- SqliteOpenMode.ReadWrite
        csb.Pooling <- false
        use conn = new SqliteConnection(csb.ToString())
        conn.Open()
        use tx = conn.BeginTransaction(false)
        use cmd = conn.CreateCommand()
        cmd.Transaction <- tx
        cmd.CommandText <- "UPDATE dataset SET title = 'Changed but not committed'"
        cmd.ExecuteNonQuery() |> ignore

        // A reader still sees the old committed dataset while the write is open.
        let during = getHomeReady db
        Assert.Equal("Tiny plant checklist", during.Title)

        let sw = Stopwatch.StartNew()

        match Importer.runImport fixtureArchive db with
        | ImportSucceeded _ -> failwith "Expected the second import to fail while the database is busy."
        | ImportFailed reason ->
            assertContains "Another import is already running" reason
            assertContains "busy" reason

        sw.Stop()
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(20.0), "The busy wait took too long.")

        tx.Rollback()
        let after = getHomeReady db
        Assert.Equal("Tiny plant checklist", after.Title)
        Assert.Equal(4, after.TaxaCount))

[<Fact>]
let ``An archive with no quote character and an Occurrence extension imports`` () =
    withTempDir (fun dir ->
        let noQuoteSettings =
            "encoding=\"UTF-8\" fieldsTerminatedBy=\"\\t\" linesTerminatedBy=\"\\n\" fieldsEnclosedBy=\"\" ignoreHeaderLines=\"1\""

        let rawTsv (rows: string list list) =
            rows |> List.map (String.concat "\t") |> String.concat "\n" |> fun s -> s + "\n"

        let core =
            sprintf
                "<core %s rowType=\"http://rs.tdwg.org/dwc/terms/Taxon\"><files><location>core.txt</location></files>%s</core>"
                noQuoteSettings
                standardCoreFields

        let occFields =
            """
            <coreid index="0"/>
            <field index="1" term="http://rs.tdwg.org/dwc/terms/occurrenceID"/>
            <field index="2" term="http://rs.tdwg.org/dwc/terms/countryCode"/>
        """

        let ext =
            sprintf
                "<extension %s rowType=\"http://rs.tdwg.org/dwc/terms/Occurrence\"><files><location>occ.txt</location></files>%s</extension>"
                noQuoteSettings
                occFields

        let meta = archiveXml None core [ ext ]

        let coreRows =
            [
                standardCoreHeader
                coreRow "t1" "taxon:1" "Quercus robur" "L." "species" "accepted" "" "Fagaceae" "Quercus" ""
            ]

        let occRows = [ [ "id"; "occurrenceID"; "countryCode" ]; [ "t1"; "occ:1"; "GN" ] ]
        let archive = Path.Combine(dir, "no-quotes.zip")
        writeTextZip archive [ "meta.xml", meta; "core.txt", rawTsv coreRows; "occ.txt", rawTsv occRows ]
        let db = Path.Combine(dir, "no-quotes.db")
        let summary = importOk archive db
        Assert.Equal(1, summary.Taxa)
        Assert.Equal(1, summary.ExtensionRows)
        let taxon = (getTaxonReady db "taxon-3a-1").Taxon.Value
        let section = taxon.OtherSections |> List.find (fun s -> s.Heading = "Occurrence")
        let facts = section.Rows |> List.head
        Assert.Contains(facts, fun f -> f.Label = "Occurrence ID" && f.Value = "occ:1")
        Assert.Contains(facts, fun f -> f.Label = "Country code" && f.Value = "GN"))

[<Fact>]
let ``Metadata reads creator organizations and keeps punctuation attached to inline text`` () =
    withTempDir (fun dir ->
        let rows =
            [
                standardCoreHeader
                coreRow "t1" "taxon:1" "Quercus robur" "L." "species" "accepted" "" "Fagaceae" "Quercus" ""
            ]

        let eml =
            """<?xml version="1.0" encoding="UTF-8"?>
<eml xmlns="eml://ecoinformatics.org/eml-2.1.1">
  <dataset>
    <title>Org checklist</title>
    <creator>
      <individualName><givenName>Ada</givenName><surName>Lovelace</surName></individualName>
      <organizationName>Analytical Engine Society</organizationName>
    </creator>
    <creator><organizationName>Second Org</organizationName></creator>
    <intellectualRights><para>Licensed under a <anchor href="https://example.org/license">CC BY 4.0</anchor>.</para></intellectualRights>
  </dataset>
</eml>
"""

        let meta =
            archiveXml
                (Some "eml.xml")
                (coreTable "http://rs.tdwg.org/dwc/terms/Taxon" "core.txt" standardCoreFields)
                []

        let archive = Path.Combine(dir, "org.zip")
        writeTextZip archive [ "meta.xml", meta; "eml.xml", eml; "core.txt", tsv rows ]
        let db = Path.Combine(dir, "org.db")
        importOk archive db |> ignore
        let info = getHomeReady db
        Assert.Equal("Org checklist", info.Title)
        Assert.Equal<Option<string>>(Some "Ada Lovelace (Analytical Engine Society); Second Org", info.Creators)
        Assert.Equal<Option<string>>(Some "Licensed under a CC BY 4.0.", info.Rights))

[<Fact>]
let ``A database with an unknown schema version is reported as broken, not overwritten by a read`` () =
    withTempDir (fun dir ->
        let db = Path.Combine(dir, "weird.db")
        let csb = SqliteConnectionStringBuilder()
        csb.DataSource <- db
        csb.Pooling <- false
        use conn = new SqliteConnection(csb.ToString())
        conn.Open()
        use cmd = conn.CreateCommand()

        cmd.CommandText <-
            "CREATE TABLE meta (key TEXT PRIMARY KEY, value TEXT NOT NULL); INSERT INTO meta (key, value) VALUES ('schema_version', '999');"

        cmd.ExecuteNonQuery() |> ignore
        conn.Close()

        match Read.getHome db with
        | Broken _ -> ()
        | other -> failwithf "Expected Broken, got %A" other)
