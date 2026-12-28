module Fowo.Tests.WebTests

open System
open System.IO
open System.Text.RegularExpressions
open Xunit
open Fowo.Core
open Fowo.Web
open Fowo.Tests.TestHelpers

let private countOccurrences (needle: string) (haystack: string) =
    Regex.Matches(haystack, Regex.Escape needle).Count

let private noticeOf (html: string) =
    let matchResult =
        Regex.Match(html, "<div class=\"notice\">.*?</div>", RegexOptions.Singleline)

    if matchResult.Success then matchResult.Value else ""

let private checkNoExternalAssets (html: string) =
    assertNotContains "<script" html
    assertNotContains "<img" html
    assertNotContains "src=" html
    assertNotContains "@import" html
    assertNotContains "url(" html

    for linkMatch in Regex.Matches(html, "<link[^>]*>") do
        assertContains "href=\"/site.css\"" linkMatch.Value

[<Fact>]
let ``Home page shows dataset details, counts and local assets only`` () =
    withTempDir (fun dir ->
        let db = loadFixture dir
        let dataset = getHomeReady db
        let html = render (Views.homeView dataset)
        let text = plainText html

        for needle in
            [
                "Tiny plant checklist"
                "Test Botanist"
                "CC0 1.0"
                "tiny-plants.zip"
                "4"
                "Taxa"
                "1"
                "Families"
                "2"
                "Common names"
                "Browse all taxa"
                "Browse families"
                "UTC"
            ] do
            assertContains needle text

        assertContains "href=\"/species\"" html
        assertContains "href=\"/families\"" html
        assertContains "href=\"/site.css\"" html
        assertContains "<form" html
        assertContains "action=\"/species\"" html
        assertContains dataset.ImportedAt html
        assertContains dataset.Title html
        assertNotContains "http://" html
        assertNotContains "https://" html
        checkNoExternalAssets html)

[<Fact>]
let ``Taxon page shows sections in order and media as a link, not an image`` () =
    withTempDir (fun dir ->
        let db = loadFixture dir
        let data = getTaxonReady db "taxon-3a-1"
        let taxon = data.Taxon.Value
        let html = render (Views.taxonView data.Dataset taxon)
        let text = plainText html

        for needle in
            [
                "Quercus robur"
                "L."
                "Rank: species"
                "Status: accepted"
                "Classification"
                "Family"
                "Fagaceae"
                "Genus"
                "Quercus"
                "Common names"
                "English oak"
                "Pedunculate oak"
                "Language: en"
                "Description"
                "A large deciduous tree."
                "Lives for centuries."
                "Type"
                "general"
                "habitat"
                "Distribution"
                "Country code"
                "NL"
                "Establishment means"
                "native"
                "References"
                "Flora Europaea, volume 1 (1993)"
                "https://example.org/ref/quercus-robur"
                "Media links"
                "Format"
                "image/jpeg"
            ] do
            assertContains needle text

        assertNotContains "Kingdom" text
        assertNotContains "Phylum" text
        assertNotContains "None" text
        assertNotContains "null" text
        assertContains "A large deciduous tree.\nLives for centuries." html
        assertContains "href=\"https://example.org/oak.jpg\"" html
        assertContains "target=\"_blank\"" html
        assertContains "rel=\"noopener noreferrer\"" html
        assertNotContains "<img" html
        assertNotContains "src=" html
        assertContains "href=\"/families/Fagaceae\"" html

        let headingIndex (name: string) =
            text.IndexOf(name, StringComparison.Ordinal)

        let order =
            [
                "Classification"
                "Common names"
                "Description"
                "Distribution"
                "References"
                "Media links"
            ]
            |> List.map headingIndex

        Assert.True(order |> List.forall (fun i -> i >= 0), "A section heading is missing.")
        Assert.Equal<int list>(order |> List.sort, order)
        checkNoExternalAssets html)

[<Fact>]
let ``Accepted-name notices link, name missing targets, and stay absent when there is no reference`` () =
    withTempDir (fun dir ->
        let db = loadFixture dir
        let dataset = getHomeReady db

        let t2 = (getTaxonReady db "taxon-3a-2").Taxon.Value
        let html2 = render (Views.taxonView dataset t2)
        let notice2 = noticeOf html2
        assertContains "Accepted name:" notice2
        assertContains "href=\"/species/taxon-3a-1\"" notice2
        assertContains "Quercus robur" notice2

        let t4 = (getTaxonReady db "taxon-3a-4").Taxon.Value
        let html4 = render (Views.taxonView dataset t4)
        let notice4 = noticeOf html4
        assertContains "taxon:missing" notice4
        assertContains "not in this dataset" notice4
        assertNotContains "<a " notice4

        let t3 = (getTaxonReady db "taxon-3a-3").Taxon.Value
        let html3 = render (Views.taxonView dataset t3)
        let text3 = plainText html3
        assertNotContains "class=\"notice\"" html3
        assertContains "Classification" text3
        assertNotContains "Common names" text3
        assertNotContains "Description" text3
        assertNotContains "Distribution" text3
        assertNotContains "References" text3
        assertNotContains "Media links" text3
        Assert.Equal(1, countOccurrences "<section" html3)

        let notFound = render (Views.taxonNotFoundView dataset)
        let notFoundText = plainText notFound
        assertContains "Taxon not found" notFoundText
        assertContains "Browse all taxa" notFoundText
        assertContains "<form" notFound
        assertContains "action=\"/species\"" notFound
        assertContains "href=\"/species\"" notFound
        assertContains dataset.Title notFound
        assertContains dataset.ImportedAt notFound)

[<Fact>]
let ``Browse and search pages show counts, keep the query, and handle no matches`` () =
    withTempDir (fun dir ->
        let db = loadFixture dir
        let dataset = getHomeReady db

        let all = getBrowseReady db "" 1
        let allHtml = render (Views.browseView dataset all.Results)
        let allText = plainText allHtml
        assertContains "4 taxa in this dataset" allText
        let i1 = allText.IndexOf("Quercus castaneifolia", StringComparison.Ordinal)
        let i2 = allText.IndexOf("Quercus pedunculiflora", StringComparison.Ordinal)
        let i3 = allText.IndexOf("Quercus petraea", StringComparison.Ordinal)
        let i4 = allText.IndexOf("Quercus robur", StringComparison.Ordinal)
        Assert.True(i1 >= 0 && i1 < i2 && i2 < i3 && i3 < i4, "Browse order is wrong.")
        assertContains "Common names: English oak; Pedunculate oak" allText
        Assert.Equal(4, countOccurrences "class=\"taxon-item\"" allHtml)

        let oak = getBrowseReady db "oak" 1
        let oakHtml = render (Views.browseView dataset oak.Results)
        let oakText = plainText oakHtml
        assertContains "value=\"oak\"" oakHtml
        assertContains "1 taxon" oakText
        assertContains "Quercus robur" oakText
        assertNotContains "Quercus petraea" oakText
        Assert.Equal(1, countOccurrences "class=\"taxon-item\"" oakHtml)

        let none = getBrowseReady db "zzzz" 1
        let noneHtml = render (Views.browseView dataset none.Results)
        let noneText = plainText noneHtml
        assertContains "value=\"zzzz\"" noneHtml
        assertContains "No taxa match \"zzzz\"." noneText
        assertContains "Browse all taxa" noneText
        assertContains "href=\"/species\"" noneHtml
        Assert.Equal(0, countOccurrences "class=\"taxon-item\"" noneHtml))

[<Fact>]
let ``Family list and family pages link taxa by genus and escape imported names`` () =
    withTempDir (fun dir ->
        let db = loadFixture dir
        let familiesData = getFamiliesReady db

        let listHtml =
            render (Views.familiesView familiesData.Dataset familiesData.Families)

        let listText = plainText listHtml
        assertContains "1 family in this dataset" listText
        assertContains "Fagaceae" listText
        assertContains "4 taxa" listText
        assertContains "href=\"/families/Fagaceae\"" listHtml
        checkNoExternalAssets listHtml

        let familyData = getFamilyReady db "Fagaceae"

        let familyHtml =
            render (Views.familyView familyData.Dataset familyData.Family.Value)

        let familyText = plainText familyHtml
        assertContains "4 taxa in 1 genus" familyText
        assertContains "Quercus" familyText
        assertContains "href=\"/species/taxon-3a-1\"" familyHtml
        assertContains "href=\"/families\"" familyHtml
        Assert.Equal(1, countOccurrences "class=\"panel genus-panel\"" familyHtml)
        checkNoExternalAssets familyHtml

        let rows =
            [
                standardCoreHeader
                coreRow "k1" "taxon:1" "Alpha plant" "" "species" "accepted" "" "<script>alert(1)</script>" "Alpha" ""
                coreRow "k2" "taxon:2" "Beta plant" "" "species" "accepted" "" "<script>alert(1)</script>" "" ""
            ]

        let escapeArchive = writeSimpleArchive dir "family-escape.zip" rows
        let escapeDb = Path.Combine(dir, "family-escape.db")
        importOk escapeArchive escapeDb |> ignore
        let escapeData = getFamiliesReady escapeDb
        let escapeItem = escapeData.Families.Items.Head
        let escapeHtml = render (Views.familiesView escapeData.Dataset escapeData.Families)
        assertContains "&lt;script&gt;alert(1)&lt;/script&gt;" escapeHtml
        assertNotContains "<script>alert(1)</script>" escapeHtml
        checkNoExternalAssets escapeHtml

        let escapePage =
            render (Views.familyView escapeData.Dataset (getFamilyReady escapeDb escapeItem.UrlKey).Family.Value)

        let escapePageText = plainText escapePage
        assertContains "<script>alert(1)</script>" escapePageText
        assertNotContains "<script>alert(1)</script>" escapePage
        assertContains "No genus given" escapePageText
        Assert.Equal(2, countOccurrences "class=\"panel genus-panel\"" escapePage)
        checkNoExternalAssets escapePage

        let notFound = render (Views.familyNotFoundView familyData.Dataset)
        let notFoundText = plainText notFound
        assertContains "Family not found" notFoundText
        assertContains "Browse all families" notFoundText
        assertContains "href=\"/families\"" notFound
        assertContains familyData.Dataset.Title notFoundText
        checkNoExternalAssets notFound)

[<Fact>]
let ``Paging links keep the query and show 25 results per page`` () =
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

        let archive = writeSimpleArchive dir "paging-web.zip" rows
        let db = Path.Combine(dir, "paging-web.db")
        importOk archive db |> ignore
        let dataset = getHomeReady db

        let page1 = getBrowseReady db "Alpha" 1
        let html1 = render (Views.browseView dataset page1.Results)
        let text1 = plainText html1
        Assert.Equal(25, countOccurrences "class=\"taxon-item\"" html1)
        assertContains "value=\"Alpha\"" html1
        assertContains "href=\"/species?q=Alpha&amp;page=2\"" html1
        assertContains "Page 1 of 2" text1
        assertContains "30 taxa" text1

        let page2 = getBrowseReady db "Alpha" 2
        let html2 = render (Views.browseView dataset page2.Results)
        let text2 = plainText html2
        Assert.Equal(5, countOccurrences "class=\"taxon-item\"" html2)
        assertContains "value=\"Alpha\"" html2
        assertContains "href=\"/species?q=Alpha\"" html2
        assertContains "Page 2 of 2" text2
        assertNotContains "page=3" html2)

[<Fact>]
let ``Imported text is escaped and unsafe links are never made`` () =
    withTempDir (fun dir ->
        let descFields =
            """
            <coreid index="0"/>
            <field index="1" term="http://rs.tdwg.org/dwc/terms/description"/>
        """

        let mediaFields =
            """
            <coreid index="0"/>
            <field index="1" term="http://purl.org/dc/terms/title"/>
            <field index="2" term="http://purl.org/dc/terms/identifier"/>
        """

        let refFields =
            """
            <coreid index="0"/>
            <field index="1" term="http://purl.org/dc/terms/references"/>
        """

        let core =
            coreTable "http://rs.tdwg.org/dwc/terms/Taxon" "core.txt" standardCoreFields

        let extensions =
            [
                extensionTable "http://rs.tdwg.org/dwc/terms/Description" "desc.txt" descFields
                extensionTable "http://rs.tdwg.org/dwc/terms/Multimedia" "media.txt" mediaFields
                extensionTable "http://rs.tdwg.org/dwc/terms/Reference" "ref.txt" refFields
            ]

        let meta = archiveXml None core extensions

        let coreRows =
            [
                standardCoreHeader
                coreRow "t1" "taxon:1" "Safe plant" "" "species" "accepted" "" "Fagaceae" "Quercus" ""
            ]

        let descRows =
            [
                [ "coreid"; "description" ]
                [ "t1"; "<script>alert(1)</script> <b>bold</b>" ]
            ]

        let mediaRows =
            [
                [ "coreid"; "title"; "identifier" ]
                [ "t1"; "Bad link"; "javascript:alert(1)" ]
            ]

        let refRows = [ [ "coreid"; "references" ]; [ "t1"; "javascript:alert(1)" ] ]
        let archive = Path.Combine(dir, "unsafe.zip")

        writeTextZip
            archive
            [
                "meta.xml", meta
                "core.txt", tsv coreRows
                "desc.txt", tsv descRows
                "media.txt", tsv mediaRows
                "ref.txt", tsv refRows
            ]

        let db = Path.Combine(dir, "unsafe.db")
        importOk archive db |> ignore
        let data = getTaxonReady db "taxon-3a-1"
        let html = render (Views.taxonView data.Dataset data.Taxon.Value)
        let text = plainText html
        assertNotContains "<script>alert(1)</script>" html
        assertNotContains "<b>bold</b>" html
        assertContains "&lt;script&gt;alert(1)&lt;/script&gt;" html
        assertContains "&lt;b&gt;bold&lt;/b&gt;" html
        assertNotContains "href=\"javascript:" html
        assertContains "<script>alert(1)</script> <b>bold</b>" text
        assertContains "javascript:alert(1)" text
        checkNoExternalAssets html

        let search = getBrowseReady db "<script>alert(1)</script>" 1
        let searchHtml = render (Views.browseView search.Dataset search.Results)
        assertNotContains "<script>alert(1)</script>" searchHtml
        assertContains "&lt;script&gt;alert(1)&lt;/script&gt;" searchHtml
        assertContains "value=\"&lt;script&gt;alert(1)&lt;/script&gt;\"" searchHtml)

[<Fact>]
let ``A section with 25 rows shows 20 blocks and a note about the other 5`` () =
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

        let archive = Path.Combine(dir, "many-descriptions-web.zip")
        writeTextZip archive [ "meta.xml", meta; "core.txt", tsv coreRows; "desc.txt", tsv descRows ]
        let db = Path.Combine(dir, "many-descriptions-web.db")
        importOk archive db |> ignore
        let data = getTaxonReady db "taxon-3a-1"
        let html = render (Views.taxonView data.Dataset data.Taxon.Value)
        let text = plainText html
        Assert.Equal(20, countOccurrences "class=\"fact-block\"" html)
        assertContains "5 more rows are stored in the database." text
        assertNotContains "25 more" text
        assertContains "Description 20" text
        assertNotContains "Description 21" text)

[<Fact>]
let ``Setup, broken and unknown pages are plain and contain no internal details`` () =
    let command = "dotnet run --project src/Fowo.Import -- import path/to/archive.zip"
    let setupHtml = render (Views.setupView command)
    let setupText = plainText setupHtml
    assertContains "No plant data is imported yet." setupText
    assertContains command setupText
    assertNotContains "<script" setupHtml
    checkNoExternalAssets setupHtml

    let brokenHtml = render (Views.brokenView ())
    let brokenText = plainText brokenHtml
    assertContains "cannot be used" brokenText
    assertContains "Import the archive again" brokenText
    assertNotContains "Exception" brokenHtml
    assertNotContains "SQLite" brokenHtml
    assertNotContains "/workspace" brokenHtml
    assertNotContains ".fs" brokenHtml
    checkNoExternalAssets brokenHtml

    let pageHtml = render (Views.pageNotFoundView None)
    assertContains "Page not found" (plainText pageHtml)
    checkNoExternalAssets pageHtml

    assertNotContains "http" Views.css
    assertNotContains "url(" Views.css
    assertNotContains "@import" Views.css
