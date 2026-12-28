module Fowo.Tests.ReadTests

open System
open System.IO
open Xunit
open Microsoft.Data.Sqlite
open Fowo.Core
open Fowo.Tests.TestHelpers

[<Fact>]
let ``Browse lists the fixture taxa in name order with up to two common names`` () =
    withTempDir (fun dir ->
        let db = loadFixture dir
        let data = getBrowseReady db "" 1
        let results = data.Results
        Assert.Equal(4, results.TotalCount)
        Assert.Equal(1, results.Page)
        Assert.Equal(1, results.TotalPages)

        Assert.Equal<string list>(
            [
                "Quercus castaneifolia"
                "Quercus pedunculiflora"
                "Quercus petraea"
                "Quercus robur"
            ],
            results.Items |> List.map (fun i -> i.ScientificName)
        )

        let robur = results.Items |> List.find (fun i -> i.ScientificName = "Quercus robur")
        Assert.Equal<string list>([ "English oak"; "Pedunculate oak" ], robur.CommonNames)
        Assert.Equal<Option<string>>(Some "L.", robur.Authorship)
        Assert.Equal<Option<string>>(Some "species", robur.Rank)
        Assert.Equal<Option<string>>(Some "accepted", robur.Status)
        Assert.Equal("taxon-3a-1", robur.UrlKey)

        let petraea =
            results.Items |> List.find (fun i -> i.ScientificName = "Quercus petraea")

        Assert.Equal<string list>([], petraea.CommonNames))

let private importGenerated (dir: string) (name: string) (rows: string list list) =
    let archive = writeSimpleArchive dir name rows
    let db = Path.Combine(dir, (name + ".db"))
    importOk archive db |> ignore
    db

[<Fact>]
let ``Fixture family list shows Fagaceae with four taxa`` () =
    withTempDir (fun dir ->
        let db = loadFixture dir
        let families = (getFamiliesReady db).Families
        Assert.Equal(1, families.TotalCount)
        let item = families.Items.Head
        Assert.Equal("Fagaceae", item.Name)
        Assert.Equal("Fagaceae", item.UrlKey)
        Assert.Equal(4, item.TaxonCount)

        let family = (getFamilyReady db "Fagaceae").Family.Value
        Assert.Equal(4, family.TaxonCount)
        Assert.Equal(1, family.Genera.Length)

        let quercus = family.Genera.Head
        Assert.Equal<Option<string>>(Some "Quercus", quercus.Genus)
        Assert.Equal(4, quercus.Taxa.Length)
        Assert.Equal("Quercus castaneifolia", quercus.Taxa.Head.ScientificName)

        let robur = (getTaxonReady db "taxon-3a-1").Taxon.Value

        Assert.Equal<FamilyRef option>(
            Some
                {
                    Name = "Fagaceae"
                    UrlKey = "Fagaceae"
                },
            robur.Family
        )

        Assert.True((getFamilyReady db "not-a-family").Family.IsNone))

[<Fact>]
let ``Family list and pages group taxa by genus and skip empty family values`` () =
    withTempDir (fun dir ->
        let rows =
            [
                standardCoreHeader
                coreRow "k1" "taxon:1" "Beta beta" "" "species" "accepted" "" "Betaaceae" "Beta" ""
                coreRow "k2" "taxon:2" "Beta alpha" "" "species" "accepted" "" "Betaaceae" "Beta" ""
                coreRow "k3" "taxon:3" "Gamma one" "" "species" "accepted" "" "Betaaceae" "Gamma" ""
                coreRow "k4" "taxon:4" "No genus plant" "" "species" "accepted" "" "Betaaceae" "" ""
                coreRow "k5" "taxon:5" "Aster one" "" "species" "accepted" "" "Asteraceae" "Aster" ""
                coreRow "k6" "taxon:6" "Loose plant" "" "species" "accepted" "" "" "Loose" ""
                coreRow "k7" "taxon:7" "Cafe plant" "" "species" "accepted" "" "Caféaceae" "Café" ""
            ]

        let db = importGenerated dir "families.zip" rows
        let listed = (getFamiliesReady db).Families
        Assert.Equal(3, listed.TotalCount)

        Assert.Equal<string list>(
            [ "Asteraceae"; "Betaaceae"; "Caféaceae" ],
            listed.Items |> List.map (fun f -> f.Name)
        )

        Assert.Equal<int list>([ 1; 4; 1 ], listed.Items |> List.map (fun f -> f.TaxonCount))
        let cafe = listed.Items |> List.find (fun f -> f.Name = "Caféaceae")
        Assert.Equal("Caf-e9-aceae", cafe.UrlKey)
        let beta = (getFamilyReady db "Betaaceae").Family.Value
        Assert.Equal("Betaaceae", beta.Name)
        Assert.Equal(4, beta.TaxonCount)
        Assert.Equal<int list>([ 2; 1; 1 ], beta.Genera |> List.map (fun g -> g.Taxa.Length))
        Assert.Equal<Option<string>>(Some "Beta", beta.Genera.[0].Genus)

        Assert.Equal<string list>(
            [ "Beta alpha"; "Beta beta" ],
            beta.Genera.[0].Taxa |> List.map (fun t -> t.ScientificName)
        )

        Assert.Equal<Option<string>>(Some "Gamma", beta.Genera.[1].Genus)
        Assert.Equal<Option<string>>(None, beta.Genera.[2].Genus)
        Assert.Equal("No genus plant", beta.Genera.[2].Taxa.Head.ScientificName)
        Assert.True((getFamilyReady db "Nope").Family.IsNone)
        let cafePage = (getFamilyReady db cafe.UrlKey).Family.Value
        Assert.Equal<string list>([ "Café" ], cafePage.Genera |> List.map (fun g -> g.Genus.Value))

        let t1 = (getTaxonReady db "taxon-3a-1").Taxon.Value

        Assert.Equal<FamilyRef option>(
            Some
                {
                    Name = "Betaaceae"
                    UrlKey = "Betaaceae"
                },
            t1.Family
        )

        let t6 = (getTaxonReady db "taxon-3a-6").Taxon.Value
        Assert.Equal<FamilyRef option>(None, t6.Family))

[<Fact>]
let ``Search matches scientific and common names, ignores case and accents, and treats wildcards literally`` () =
    withTempDir (fun dir ->
        let rows =
            [
                standardCoreHeader
                coreRow "k1" "z:1" "Café" "" "" "" "" "" "" ""
                coreRow "k2" "a:1" "Cafe" "" "" "" "" "" "" ""
                coreRow "k3" "p:1" "One_Hundred" "" "" "" "" "" "" ""
                coreRow "k4" "p:2" "OneXHundred" "" "" "" "" "" "" ""
                coreRow "k5" "p:3" "Fifty% oak" "" "" "" "" "" "" ""
                coreRow "k6" "p:4" "Fifty percent oak" "" "" "" "" "" "" ""
            ]

        let db = importGenerated dir "search.zip" rows

        let names query =
            let data = getBrowseReady db query 1
            data.Results.Items |> List.map (fun i -> i.ScientificName)

        Assert.Equal<string list>([ "Cafe"; "Café" ], names "cafe")
        Assert.Equal<string list>([ "Cafe"; "Café" ], names "CAFÉ")
        Assert.Equal<string list>([ "Cafe"; "Café" ], names "  cafe  ")
        Assert.Equal<string list>([ "One_Hundred" ], names "_")
        Assert.Equal<string list>([ "Fifty% oak" ], names "%")
        Assert.Equal<string list>([ "Fifty percent oak" ], names "percent")
        Assert.Equal<string list>([], names "zzzz")
        Assert.Equal(6, (getBrowseReady db "   " 1).Results.TotalCount))

[<Fact>]
let ``Fixture searches find scientific names, common names and synonyms once each`` () =
    withTempDir (fun dir ->
        let db = loadFixture dir
        let querc = getBrowseReady db "querc" 1
        Assert.Equal(4, querc.Results.TotalCount)
        let oak = getBrowseReady db "oak" 1
        Assert.Equal(1, oak.Results.TotalCount)
        Assert.Equal("Quercus robur", oak.Results.Items.Head.ScientificName)
        let pedunc = getBrowseReady db "PEDUNC" 1
        let peduncNames = pedunc.Results.Items |> List.map (fun i -> i.ScientificName)
        Assert.Contains("Quercus robur", peduncNames)
        Assert.Contains("Quercus pedunculiflora", peduncNames)
        Assert.Equal(2, pedunc.Results.TotalCount)
        let none = getBrowseReady db "zzzz" 1
        Assert.Equal(0, none.Results.TotalCount)
        Assert.Equal<TaxonListItem list>([], none.Results.Items))

[<Fact>]
let ``Paging returns 25 results per page and normalizes bad page numbers`` () =
    withTempDir (fun dir ->
        let rows =
            [ standardCoreHeader ]
            @ [
                for i in 1..30 ->
                    coreRow
                        (sprintf "k%d" i)
                        (sprintf "taxon:%d" i)
                        (sprintf "Alpha %02d" i)
                        ""
                        "species"
                        "accepted"
                        ""
                        ""
                        ""
                        ""
            ]

        let db = importGenerated dir "paging.zip" rows
        let page1 = getBrowseReady db "" 1
        Assert.Equal(30, page1.Results.TotalCount)
        Assert.Equal(2, page1.Results.TotalPages)
        Assert.Equal(25, page1.Results.Items.Length)
        Assert.Equal("Alpha 01", page1.Results.Items.Head.ScientificName)
        let page2 = getBrowseReady db "" 2
        Assert.Equal(5, page2.Results.Items.Length)
        Assert.Equal("Alpha 26", page2.Results.Items.Head.ScientificName)
        Assert.Equal("Alpha 30", (List.last page2.Results.Items).ScientificName)
        Assert.Equal(1, (getBrowseReady db "" 0).Results.Page)
        Assert.Equal(1, (getBrowseReady db "" -5).Results.Page)
        Assert.Equal(2, (getBrowseReady db "" 999).Results.Page)
        Assert.Equal(5, (getBrowseReady db "" 999).Results.Items.Length)
        let searched = getBrowseReady db "Alpha" 2
        Assert.Equal("Alpha", searched.Results.Query)
        Assert.Equal(30, searched.Results.TotalCount)
        Assert.Equal(2, searched.Results.Page)
        Assert.Equal(5, searched.Results.Items.Length))

[<Fact>]
let ``The fixture taxon pages contain the expected facts in order`` () =
    withTempDir (fun dir ->
        let db = loadFixture dir
        let data = getTaxonReady db "taxon-3a-1"
        let taxon = data.Taxon.Value
        Assert.Equal("Quercus robur", taxon.ScientificName)
        Assert.Equal<Option<string>>(Some "L.", taxon.Authorship)
        Assert.Equal<Option<string>>(Some "species", taxon.Rank)
        Assert.Equal<Option<string>>(Some "accepted", taxon.Status)
        Assert.Equal<AcceptedNotice>(NoAcceptedNotice, taxon.AcceptedNotice)
        Assert.Equal<(string * string) list>([ "Family", "Fagaceae"; "Genus", "Quercus" ], taxon.Classification)
        Assert.Equal(2, taxon.CommonNamesTotal)
        let names = taxon.CommonNames |> List.map (fun c -> c.Name)
        Assert.Equal<string list>([ "English oak"; "Pedunculate oak" ], names)
        Assert.Equal<Option<string>>(None, taxon.CommonNames.[0].Language)
        Assert.Equal<Option<string>>(Some "en", taxon.CommonNames.[1].Language)
        Assert.Equal(2, taxon.DescriptionTotal)
        Assert.Equal(2, taxon.DescriptionRows.Length)

        let firstDescription =
            taxon.DescriptionRows.Head |> List.find (fun f -> f.Label = "Description")

        Assert.Equal("A large deciduous tree.\nLives for centuries.", firstDescription.Value)
        Assert.Equal(1, taxon.DistributionTotal)
        let distribution = taxon.DistributionRows.Head
        Assert.Contains(distribution, fun f -> f.Label = "Country code" && f.Value = "NL")
        Assert.Contains(distribution, fun f -> f.Label = "Establishment means" && f.Value = "native")
        Assert.Equal(1, taxon.ReferenceTotal)
        let reference = taxon.ReferenceRows.Head
        Assert.Contains(reference, fun f -> f.Value = "https://example.org/ref/quercus-robur")
        Assert.Equal(1, taxon.MediaTotal)
        let media = taxon.MediaRows.Head
        Assert.Contains(media, fun f -> f.Label = "Identifier" && f.Value = "https://example.org/oak.jpg")
        Assert.Equal<string list>([], taxon.OtherSections |> List.map (fun s -> s.Heading))

        let t2 = (getTaxonReady db "taxon-3a-2").Taxon.Value
        Assert.Equal<AcceptedNotice>(AcceptedLink("Quercus robur", "taxon-3a-1"), t2.AcceptedNotice)
        let t4 = (getTaxonReady db "taxon-3a-4").Taxon.Value
        Assert.Equal<AcceptedNotice>(AcceptedMissing "taxon:missing", t4.AcceptedNotice)
        let t3 = (getTaxonReady db "taxon-3a-3").Taxon.Value
        Assert.Equal<AcceptedNotice>(NoAcceptedNotice, t3.AcceptedNotice)
        Assert.Equal<(string * string) list>([ "Family", "Fagaceae"; "Genus", "Quercus" ], t3.Classification)
        Assert.Equal(0, t3.CommonNamesTotal)
        Assert.Equal(0, t3.DescriptionTotal)
        Assert.Equal(0, t3.DistributionTotal)
        Assert.Equal(0, t3.ReferenceTotal)
        Assert.Equal(0, t3.MediaTotal)
        Assert.Equal(0, t3.OtherSections.Length)

        let unknown = getTaxonReady db "not-a-key"
        Assert.True(unknown.Taxon.IsNone))

[<Fact>]
let ``Accepted-name literals, missing targets and self references follow the rules`` () =
    withTempDir (fun dir ->
        let fields =
            standardCoreFields
            + """<field index="10" term="http://rs.tdwg.org/dwc/terms/acceptedNameUsage"/>"""

        let header = standardCoreHeader @ [ "acceptedNameUsage" ]

        let rows =
            [
                header
                coreRow "t1" "taxon:1" "Quercus alpha" "" "species" "accepted" "" "Fagaceae" "Quercus" ""
                @ [ "" ]
                coreRow "t2" "taxon:2" "Quercus beta" "" "species" "synonym" "taxon:2" "Fagaceae" "Quercus" ""
                @ [ "" ]
                coreRow "t3" "taxon:3" "Quercus gamma" "" "species" "synonym" "" "Fagaceae" "Quercus" ""
                @ [ "Quercus alpha" ]
                coreRow "t4" "taxon:4" "Quercus delta" "" "species" "synonym" "taxon:missing" "Fagaceae" "Quercus" ""
                @ [ "Quercus alpha (literal)" ]
                coreRow "t5" "taxon:5" "Quercus epsilon" "" "species" "SYNONYM" "" "Fagaceae" "Quercus" ""
                @ [ "" ]
                coreRow "t6" "taxon:6" "Quercus zeta" "" "species" "synonym" "taxon:1" "Fagaceae" "Quercus" ""
                @ [ "" ]
            ]

        let meta =
            archiveXml None (coreTable "http://rs.tdwg.org/dwc/terms/Taxon" "core.txt" fields) []

        let archive = Path.Combine(dir, "accepted.zip")
        writeTextZip archive [ "meta.xml", meta; "core.txt", tsv rows ]
        let db = Path.Combine(dir, "accepted.db")
        importOk archive db |> ignore

        let notice urlKey =
            (getTaxonReady db urlKey).Taxon.Value.AcceptedNotice

        Assert.Equal<AcceptedNotice>(NoAcceptedNotice, notice "taxon-3a-1")
        Assert.Equal<AcceptedNotice>(NoAcceptedNotice, notice "taxon-3a-2")
        Assert.Equal<AcceptedNotice>(AcceptedMissing "Quercus alpha", notice "taxon-3a-3")
        Assert.Equal<AcceptedNotice>(AcceptedMissing "Quercus alpha (literal)", notice "taxon-3a-4")
        Assert.Equal<AcceptedNotice>(NoAcceptedNotice, notice "taxon-3a-5")
        Assert.Equal<AcceptedNotice>(AcceptedLink("Quercus alpha", "taxon-3a-1"), notice "taxon-3a-6"))

[<Fact>]
let ``A section with 25 rows shows 20 rows and keeps all rows in the database`` () =
    withTempDir (fun dir ->
        let descFields =
            """
            <coreid index="0"/>
            <field index="1" term="http://rs.tdwg.org/dwc/terms/description"/>
            <field index="2" term="http://rs.tdwg.org/dwc/terms/type"/>
        """

        let core =
            coreTable "http://rs.tdwg.org/dwc/terms/Taxon" "core.txt" standardCoreFields

        let ext =
            extensionTable "http://rs.tdwg.org/dwc/terms/Description" "desc.txt" descFields

        let meta = archiveXml None core [ ext ]

        let coreRows =
            [
                standardCoreHeader
                coreRow "t1" "taxon:1" "Quercus robur" "L." "species" "accepted" "" "Fagaceae" "Quercus" ""
            ]

        let descRows =
            [ [ "coreid"; "description"; "type" ] ]
            @ [ for i in 1..25 -> [ "t1"; sprintf "Description %d" i; "general" ] ]

        let archive = Path.Combine(dir, "many-descriptions.zip")
        writeTextZip archive [ "meta.xml", meta; "core.txt", tsv coreRows; "desc.txt", tsv descRows ]
        let db = Path.Combine(dir, "many-descriptions.db")
        importOk archive db |> ignore
        let taxon = (getTaxonReady db "taxon-3a-1").Taxon.Value
        Assert.Equal(20, taxon.DescriptionRows.Length)
        Assert.Equal(25, taxon.DescriptionTotal)

        Assert.Equal(
            "Description 1",
            (taxon.DescriptionRows.Head |> List.find (fun f -> f.Label = "Description")).Value
        )

        let csb = SqliteConnectionStringBuilder()
        csb.DataSource <- db
        csb.Mode <- SqliteOpenMode.ReadOnly
        csb.Pooling <- false
        use conn = new SqliteConnection(csb.ToString())
        conn.Open()
        use cmd = conn.CreateCommand()
        cmd.CommandText <- "SELECT COUNT(DISTINCT row_num) FROM taxon_facts WHERE section = 'Description'"
        Assert.Equal(25L, Convert.ToInt64(cmd.ExecuteScalar())))

[<Fact>]
let ``The database state distinguishes missing, empty, unknown and corrupt files`` () =
    withTempDir (fun dir ->
        match Read.getHome (Path.Combine(dir, "missing.db")) with
        | NoData -> ()
        | other -> failwithf "Missing file: expected NoData, got %A" other

        let zero = Path.Combine(dir, "zero.db")
        File.WriteAllBytes(zero, [||])

        match Read.getHome zero with
        | NoData -> ()
        | other -> failwithf "Zero byte file: expected NoData, got %A" other

        let corrupt = Path.Combine(dir, "corrupt.db")
        File.WriteAllText(corrupt, "this is not a SQLite database")

        match Read.getHome corrupt with
        | Broken _ -> ()
        | other -> failwithf "Corrupt file: expected Broken, got %A" other

        let empty = Path.Combine(dir, "empty.db")
        let csb = SqliteConnectionStringBuilder()
        csb.DataSource <- empty
        csb.Pooling <- false

        do
            use conn = new SqliteConnection(csb.ToString())
            conn.Open()
            use cmd = conn.CreateCommand()
            cmd.CommandText <- "CREATE TABLE meta (key TEXT PRIMARY KEY, value TEXT NOT NULL)"
            cmd.ExecuteNonQuery() |> ignore

        match Read.getHome empty with
        | Broken _ -> ()
        | other -> failwithf "Missing schema version: expected Broken, got %A" other

        let validEmpty = Path.Combine(dir, "valid-empty.db")
        let csb2 = SqliteConnectionStringBuilder()
        csb2.DataSource <- validEmpty
        csb2.Pooling <- false

        do
            use conn = new SqliteConnection(csb2.ToString())
            conn.Open()

            for sql in Schema.createTables do
                use cmd = conn.CreateCommand()
                cmd.CommandText <- sql
                cmd.ExecuteNonQuery() |> ignore

            use cmd = conn.CreateCommand()

            cmd.CommandText <-
                "INSERT INTO meta (key, value) VALUES ('schema_version', '"
                + Schema.versionText
                + "')"

            cmd.ExecuteNonQuery() |> ignore

        match Read.getHome validEmpty with
        | NoData -> ()
        | other -> failwithf "Valid empty database: expected NoData, got %A" other)
