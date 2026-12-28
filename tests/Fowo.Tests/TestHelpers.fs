module Fowo.Tests.TestHelpers

open System
open System.IO
open System.IO.Compression
open System.Net
open System.Text
open System.Text.RegularExpressions
open Xunit
open Giraffe.ViewEngine
open Fowo.Core

let repoRoot =
    let rec find (dir: DirectoryInfo) =
        if isNull dir then
            failwith "Could not find the repository root."
        elif File.Exists(Path.Combine(dir.FullName, "Fowo.slnx")) then
            dir.FullName
        else
            find dir.Parent

    find (DirectoryInfo(AppContext.BaseDirectory))

let fixtureArchive = Path.Combine(repoRoot, "tests", "fixtures", "tiny-plants.zip")

let withTempDir (action: string -> unit) =
    let dir =
        Path.Combine(Path.GetTempPath(), "fowo-tests", Guid.NewGuid().ToString("N"))

    Directory.CreateDirectory(dir) |> ignore

    try
        action dir
    finally
        try
            Directory.Delete(dir, true)
        with _ ->
            ()

/// Write rows as quoted, tab-separated text with a header line.
let tsv (rows: string list list) =
    let escape (value: string) =
        "\"" + value.Replace("\"", "\"\"") + "\""

    let text =
        rows
        |> List.map (fun cells -> cells |> List.map escape |> String.concat "\t")
        |> String.concat "\n"

    if text = "" then "" else text + "\n"

let tabSettings =
    "encoding=\"UTF-8\" fieldsTerminatedBy=\"\\t\" linesTerminatedBy=\"\\n\" fieldsEnclosedBy=\"&quot;\" ignoreHeaderLines=\"1\""

let standardCoreFields =
    """
    <id index="0"/>
    <field index="1" term="http://rs.tdwg.org/dwc/terms/taxonID"/>
    <field index="2" term="http://rs.tdwg.org/dwc/terms/scientificName"/>
    <field index="3" term="http://rs.tdwg.org/dwc/terms/scientificNameAuthorship"/>
    <field index="4" term="http://rs.tdwg.org/dwc/terms/taxonRank"/>
    <field index="5" term="http://rs.tdwg.org/dwc/terms/taxonomicStatus"/>
    <field index="6" term="http://rs.tdwg.org/dwc/terms/acceptedNameUsageID"/>
    <field index="7" term="http://rs.tdwg.org/dwc/terms/family"/>
    <field index="8" term="http://rs.tdwg.org/dwc/terms/genus"/>
    <field index="9" term="http://rs.tdwg.org/dwc/terms/vernacularName"/>
    """

let standardCoreHeader =
    [
        "id"
        "taxonID"
        "scientificName"
        "scientificNameAuthorship"
        "taxonRank"
        "taxonomicStatus"
        "acceptedNameUsageID"
        "family"
        "genus"
        "vernacularName"
    ]

let coreRow id taxonId name authorship rank status acceptedId family genus vernacular =
    [
        id
        taxonId
        name
        authorship
        rank
        status
        acceptedId
        family
        genus
        vernacular
    ]

let coreTable (rowType: string) (file: string) (fields: string) =
    sprintf "<core %s rowType=\"%s\"><files><location>%s</location></files>%s</core>" tabSettings rowType file fields

let extensionTable (rowType: string) (file: string) (fields: string) =
    sprintf
        "<extension %s rowType=\"%s\"><files><location>%s</location></files>%s</extension>"
        tabSettings
        rowType
        file
        fields

let archiveXml (metadata: string option) (core: string) (extensions: string list) =
    let metaAttribute =
        match metadata with
        | Some value -> sprintf " metadata=\"%s\"" value
        | None -> ""

    sprintf
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<archive xmlns=\"http://rs.tdwg.org/dwc/text/\"%s>\n%s\n%s\n</archive>\n"
        metaAttribute
        core
        (String.concat "\n" extensions)

let writeTextZip (path: string) (files: (string * string) list) =
    use stream = File.Create path
    use zip = new ZipArchive(stream, ZipArchiveMode.Create)

    for (name, content) in files do
        let entry = zip.CreateEntry(name)
        use target = entry.Open()
        let bytes = Encoding.UTF8.GetBytes content
        target.Write(bytes, 0, bytes.Length)

/// A valid taxon-core archive with one plain core file and no metadata.
let writeSimpleArchive (dir: string) (name: string) (rows: string list list) =
    let path = Path.Combine(dir, name)

    let meta =
        archiveXml None (coreTable "http://rs.tdwg.org/dwc/terms/Taxon" "core.txt" standardCoreFields) []

    writeTextZip path [ "meta.xml", meta; "core.txt", tsv rows ]
    path

let importOk (archivePath: string) (dbPath: string) =
    match Importer.runImport archivePath dbPath with
    | ImportSucceeded summary -> summary
    | ImportFailed reason -> failwithf "Import failed: %s" reason

let loadFixture (dir: string) =
    let db = Path.Combine(dir, "plants.db")
    importOk fixtureArchive db |> ignore
    db

let runCli (args: string list) =
    use out = new StringWriter()
    use err = new StringWriter()
    let code = Fowo.Import.Cli.run (List.toArray args) out err
    code, out.ToString(), err.ToString()

let render (node: XmlNode) = RenderView.AsString.htmlDocument node

let plainText (html: string) =
    let withoutTags = Regex.Replace(html, "<[^>]+>", " | ")
    let decoded = WebUtility.HtmlDecode withoutTags
    Regex.Replace(decoded, @"(\s*\|\s*)+", " | ").Trim()

let assertContains (needle: string) (haystack: string) =
    Assert.True(
        haystack.Contains(needle, StringComparison.Ordinal),
        sprintf "Expected to find '%s' in:\n%s" needle haystack
    )

let assertNotContains (needle: string) (haystack: string) =
    Assert.False(
        haystack.Contains(needle, StringComparison.Ordinal),
        sprintf "Did not expect to find '%s' in:\n%s" needle haystack
    )

let getHomeReady (db: string) =
    match Read.getHome db with
    | Ready dataset -> dataset
    | other -> failwithf "Expected a ready database, got %A" other

let getBrowseReady (db: string) (query: string) (page: int) =
    match Read.getBrowse db query page with
    | Ready data -> data
    | other -> failwithf "Expected browse results, got %A" other

let getFamiliesReady (db: string) =
    match Read.getFamilies db with
    | Ready data -> data
    | other -> failwithf "Expected family list, got %A" other

let getFamilyReady (db: string) (urlKey: string) =
    match Read.getFamily db urlKey with
    | Ready data -> data
    | other -> failwithf "Expected family data, got %A" other

let getTaxonReady (db: string) (urlKey: string) =
    match Read.getTaxon db urlKey with
    | Ready data -> data
    | other -> failwithf "Expected taxon data, got %A" other
