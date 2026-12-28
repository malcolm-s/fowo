module Fowo.Web.Views

open System
open Giraffe.ViewEngine
open Fowo.Core

let defaultImportCommand =
    "dotnet run --project src/Fowo.Import -- import path/to/archive.zip"

let private searchForm (query: string) =
    form
        [
            attr "method" "get"
            attr "action" "/species"
            attr "role" "search"
            _class "search-form"
        ]
        [
            label [ attr "for" "q"; _class "visually-hidden" ] [ encodedText "Search plants by name" ]
            input
                [
                    _type "search"
                    _id "q"
                    _name "q"
                    _value query
                    attr "placeholder" "Search name"
                    attr "autocomplete" "off"
                ]
            button [ _type "submit" ] [ encodedText "Search" ]
        ]

let private layout (pageTitle: string) (dataset: DatasetInfo option) (searchQuery: string) (content: XmlNode list) =
    let headerInner =
        div
            [ _class "header-inner" ]
            [
                a [ _href "/"; _class "brand" ] [ encodedText "fowo" ]
                (match dataset with
                 | Some _ ->
                     nav
                         [ attr "aria-label" "Main"; _class "main-nav" ]
                         [
                             a [ _href "/" ] [ encodedText "Home" ]
                             a [ _href "/species" ] [ encodedText "All taxa" ]
                             a [ _href "/families" ] [ encodedText "Families" ]
                         ]
                 | None -> div [] [])
                (match dataset with
                 | Some _ -> searchForm searchQuery
                 | None -> div [] [])
            ]

    let footerNode =
        match dataset with
        | Some d ->
            footer
                [ _class "site-footer" ]
                [
                    div
                        [ _class "wrap footer-inner" ]
                        [
                            p [] [ encodedText d.Title ]
                            p [] [ encodedText (sprintf "Imported at %s UTC" d.ImportedAt) ]
                        ]
                ]
        | None ->
            footer
                [ _class "site-footer" ]
                [
                    div
                        [ _class "wrap footer-inner" ]
                        [ p [] [ encodedText "fowo · plant species from Darwin Core Archives" ] ]
                ]

    html
        [ attr "lang" "en" ]
        [
            head
                []
                [
                    meta [ attr "charset" "utf-8" ]
                    meta [ attr "name" "viewport"; attr "content" "width=device-width, initial-scale=1" ]
                    title [] [ encodedText (sprintf "%s - fowo" pageTitle) ]
                    link [ _rel "stylesheet"; _href "/site.css" ]
                ]
            body
                []
                [
                    a [ _href "#main"; _class "skip-link" ] [ encodedText "Skip to content" ]
                    header [ _class "site-header" ] [ headerInner ]
                    main [ _id "main"; _class "wrap" ] content
                    footerNode
                ]
        ]

let homeView (dataset: DatasetInfo) =
    let metaRow (label: string) (value: string) =
        div
            [ _class "fact" ]
            [
                dt [] [ encodedText label ]
                dd [ _class "fact-value" ] [ encodedText value ]
            ]

    let stat (label: string) (count: int) =
        div
            [ _class "stat" ]
            [
                span [ _class "stat-number" ] [ encodedText (string count) ]
                span [ _class "stat-label" ] [ encodedText label ]
            ]

    layout
        dataset.Title
        (Some dataset)
        ""
        [
            p [ _class "eyebrow" ] [ encodedText "Plant dataset" ]
            h1 [] [ encodedText dataset.Title ]
            dl
                [ _class "facts dataset-meta" ]
                [
                    match dataset.Creators with
                    | Some creators -> yield metaRow "Creators" creators
                    | None -> ()
                    match dataset.PublicationDate with
                    | Some date -> yield metaRow "Published" date
                    | None -> ()
                    match dataset.Rights with
                    | Some rights -> yield metaRow "Rights" rights
                    | None -> ()
                    yield metaRow "Source archive" dataset.SourceArchive
                    yield metaRow "Imported at" (sprintf "%s UTC" dataset.ImportedAt)
                ]
            div
                [ _class "stat-grid" ]
                [
                    stat "Taxa" dataset.TaxaCount
                    stat "Families" dataset.FamiliesCount
                    stat "Common names" dataset.CommonNamesCount
                ]
            p
                [ _class "home-actions" ]
                [
                    a [ _href "/species"; _class "button" ] [ encodedText "Browse all taxa" ]
                    a [ _href "/families"; _class "button secondary" ] [ encodedText "Browse families" ]
                ]
        ]

let private browseUrl (query: string) (page: int) =
    let parts = ResizeArray<string>()

    if query <> "" then
        parts.Add("q=" + Uri.EscapeDataString query)

    if page > 1 then
        parts.Add("page=" + string page)

    if parts.Count = 0 then
        "/species"
    else
        "/species?" + String.Join("&", parts)

let private taxonCountText (count: int) =
    if count = 1 then "1 taxon" else sprintf "%d taxa" count

let private genusCountText (count: int) =
    if count = 1 then "1 genus" else sprintf "%d genera" count

let private taxonItemView (headingTag: XmlAttribute list -> XmlNode list -> XmlNode) (item: TaxonListItem) =
    li
        [ _class "taxon-item" ]
        [
            yield
                headingTag
                    [ _class "taxon-item-name" ]
                    [ a [ _href ("/species/" + item.UrlKey) ] [ encodedText item.ScientificName ] ]
            match item.Authorship with
            | Some authorship -> yield p [ _class "authorship" ] [ encodedText authorship ]
            | None -> ()
            if item.Rank.IsSome || item.Status.IsSome then
                yield
                    div
                        [ _class "item-meta" ]
                        [
                            match item.Rank with
                            | Some rank -> yield span [ _class "meta-item" ] [ encodedText ("Rank: " + rank) ]
                            | None -> ()
                            match item.Status with
                            | Some status -> yield span [ _class "meta-item" ] [ encodedText ("Status: " + status) ]
                            | None -> ()
                        ]
            match item.CommonNames with
            | [] -> ()
            | names ->
                yield p [ _class "common-names-line" ] [ encodedText ("Common names: " + String.Join("; ", names)) ]
        ]

let browseView (dataset: DatasetInfo) (results: BrowsePage) =
    let countText = taxonCountText results.TotalCount
    let heading = if results.Query = "" then "All taxa" else "Search results"

    let summaryText =
        if results.Query = "" then
            sprintf "%s in this dataset" countText
        else
            sprintf "%s match your search" countText

    let pager =
        if results.TotalPages > 1 then
            let link label page =
                a [ _href (browseUrl results.Query page); _class "pager-link" ] [ encodedText label ]

            [
                nav
                    [ attr "aria-label" "Pages"; _class "pager" ]
                    [
                        if results.Page > 1 then
                            yield link "Previous" (results.Page - 1)
                        yield
                            span
                                [ _class "pager-status" ]
                                [ encodedText (sprintf "Page %d of %d" results.Page results.TotalPages) ]
                        if results.Page < results.TotalPages then
                            yield link "Next" (results.Page + 1)
                    ]
            ]
        else
            []

    let body =
        if results.TotalCount = 0 then
            [
                div
                    [ _class "empty-state" ]
                    [
                        p [] [ encodedText (sprintf "No taxa match \"%s\"." results.Query) ]
                        p [] [ a [ _href "/species" ] [ encodedText "Browse all taxa" ] ]
                    ]
            ]
        else
            [
                ul [ _class "taxon-list" ] [ for item in results.Items -> taxonItemView h2 item ]
            ]
            @ pager

    layout
        heading
        (Some dataset)
        results.Query
        ([
            p [ _class "eyebrow" ] [ encodedText "Taxa" ]
            h1 [] [ encodedText heading ]
            p [ _class "result-count" ] [ encodedText summaryText ]
         ]
         @ body)

let familiesView (dataset: DatasetInfo) (families: FamilyListPage) =
    let countText =
        if families.TotalCount = 1 then
            "1 family in this dataset"
        else
            sprintf "%d families in this dataset" families.TotalCount

    let body =
        if families.Items.IsEmpty then
            [
                div [ _class "empty-state" ] [ p [] [ encodedText "No families in this dataset." ] ]
            ]
        else
            [
                ul
                    [ _class "family-list" ]
                    [
                        for family in families.Items ->
                            li
                                [ _class "family-item" ]
                                [
                                    h2
                                        [ _class "family-item-name" ]
                                        [ a [ _href ("/families/" + family.UrlKey) ] [ encodedText family.Name ] ]
                                    p [ _class "family-count" ] [ encodedText (taxonCountText family.TaxonCount) ]
                                ]
                    ]
            ]

    layout
        "Families"
        (Some dataset)
        ""
        ([
            p [ _class "eyebrow" ] [ encodedText "Taxa" ]
            h1 [] [ encodedText "Families" ]
            p [ _class "result-count" ] [ encodedText countText ]
         ]
         @ body)

let familyView (dataset: DatasetInfo) (family: FamilyPage) =
    let summaryText =
        sprintf "%s in %s" (taxonCountText family.TaxonCount) (genusCountText family.Genera.Length)

    let genusSections =
        [
            for group in family.Genera ->
                let heading =
                    match group.Genus with
                    | Some genus -> genus
                    | None -> "No genus given"

                section
                    [ _class "panel genus-panel" ]
                    [
                        h2 [] [ encodedText heading ]
                        ul [ _class "taxon-list" ] [ for item in group.Taxa -> taxonItemView h3 item ]
                    ]
        ]

    layout
        family.Name
        (Some dataset)
        ""
        ([
            p [ _class "eyebrow" ] [ a [ _href "/families" ] [ encodedText "Families" ] ]
            h1 [] [ encodedText family.Name ]
            p [ _class "result-count" ] [ encodedText summaryText ]
         ]
         @ genusSections)

let private valueNode (linkUrls: bool) (value: string) : XmlNode =
    if linkUrls then
        match Text.safeHttpUrl value with
        | Some url -> a [ _href url; _rel "noopener noreferrer"; _target "_blank" ] [ encodedText url ]
        | None -> encodedText value
    else
        encodedText value

let private factList (linkUrls: bool) (facts: Fact list) =
    dl
        [ _class "facts" ]
        [
            for fact in facts ->
                div
                    [ _class "fact" ]
                    [
                        dt [] [ encodedText fact.Label ]
                        dd [ _class "fact-value" ] [ valueNode linkUrls fact.Value ]
                    ]
        ]

let private factBlocks (linkUrls: bool) (rows: Fact list list) =
    [ for facts in rows -> div [ _class "fact-block" ] [ factList linkUrls facts ] ]

let private moreNote (shown: int) (total: int) =
    let more = total - shown

    if more <= 0 then
        []
    elif more = 1 then
        [
            p [ _class "more-rows" ] [ encodedText "1 more row is stored in the database." ]
        ]
    else
        [
            p [ _class "more-rows" ] [ encodedText (sprintf "%d more rows are stored in the database." more) ]
        ]

let private panel (heading: string) (children: XmlNode list) =
    section [ _class "panel" ] ([ h2 [] [ encodedText heading ] ] @ children)

let private mediaBlock (facts: Fact list) =
    let findValue label =
        facts
        |> List.tryFind (fun f -> f.Label = label)
        |> Option.map (fun f -> f.Value)

    let title = findValue "Title"
    let identifier = findValue "Identifier"

    let link =
        let fromIdentifier =
            match identifier with
            | Some id ->
                match Text.safeHttpUrl id with
                | Some url ->
                    let text =
                        match title with
                        | Some t -> t
                        | None -> id

                    Some(url, text, [ "Title"; "Identifier" ])
                | None -> None
            | None -> None

        match fromIdentifier with
        | Some found -> Some found
        | None ->
            match title with
            | Some t ->
                match Text.safeHttpUrl t with
                | Some url -> Some(url, t, [ "Title" ])
                | None -> None
            | None -> None

    let rest =
        match link with
        | Some(_, _, hiddenLabels) -> facts |> List.filter (fun f -> not (List.contains f.Label hiddenLabels))
        | None -> facts

    [
        match link with
        | Some(url, text, _) ->
            yield
                p
                    [ _class "media-link" ]
                    [
                        a [ _href url; _rel "noopener noreferrer"; _target "_blank" ] [ encodedText text ]
                    ]
        | None -> ()
        if not rest.IsEmpty then
            yield factList false rest
    ]

let taxonView (dataset: DatasetInfo) (taxon: TaxonPage) =
    let noticeNodes =
        match taxon.AcceptedNotice with
        | NoAcceptedNotice -> []
        | AcceptedLink(name, urlKey) ->
            [
                div
                    [ _class "notice" ]
                    [
                        p
                            []
                            [
                                encodedText "Accepted name: "
                                a [ _href ("/species/" + urlKey) ] [ encodedText name ]
                            ]
                    ]
            ]
        | AcceptedMissing target ->
            [
                div
                    [ _class "notice" ]
                    [
                        p
                            []
                            [
                                encodedText (sprintf "Accepted name: %s. This name is not in this dataset." target)
                            ]
                    ]
            ]

    let headerMeta =
        [
            match taxon.Rank with
            | Some rank -> yield span [ _class "meta-item" ] [ encodedText ("Rank: " + rank) ]
            | None -> ()
            match taxon.Status with
            | Some status -> yield span [ _class "meta-item" ] [ encodedText ("Status: " + status) ]
            | None -> ()
        ]

    let classification =
        if taxon.Classification.IsEmpty then
            []
        else
            [
                panel
                    "Classification"
                    [
                        dl
                            [ _class "facts" ]
                            [
                                for (label, value) in taxon.Classification ->
                                    let valueNode =
                                        match taxon.Family with
                                        | Some family when label = "Family" && family.Name = value ->
                                            a [ _href ("/families/" + family.UrlKey) ] [ encodedText value ]
                                        | _ -> encodedText value

                                    div
                                        [ _class "fact" ]
                                        [ dt [] [ encodedText label ]; dd [ _class "fact-value" ] [ valueNode ] ]
                            ]
                    ]
            ]

    let commonNames =
        if taxon.CommonNames.IsEmpty then
            []
        else
            [
                panel
                    "Common names"
                    ([
                        ul
                            [ _class "common-name-list" ]
                            [
                                for entry in taxon.CommonNames ->
                                    li
                                        []
                                        ([ span [ _class "common-name" ] [ encodedText entry.Name ] ]
                                         @ (match entry.Language with
                                            | Some language ->
                                                [
                                                    span
                                                        [ _class "name-meta" ]
                                                        [ encodedText ("Language: " + language) ]
                                                ]
                                            | None -> [])
                                         @ (match entry.Country with
                                            | Some country ->
                                                [ span [ _class "name-meta" ] [ encodedText ("Country: " + country) ] ]
                                            | None -> []))
                            ]
                     ]
                     @ moreNote (List.length taxon.CommonNames) taxon.CommonNamesTotal)
            ]

    let description =
        if taxon.DescriptionRows.IsEmpty then
            []
        else
            [
                panel
                    "Description"
                    (factBlocks false taxon.DescriptionRows
                     @ moreNote (List.length taxon.DescriptionRows) taxon.DescriptionTotal)
            ]

    let distribution =
        if taxon.DistributionRows.IsEmpty then
            []
        else
            [
                panel
                    "Distribution"
                    (factBlocks false taxon.DistributionRows
                     @ moreNote (List.length taxon.DistributionRows) taxon.DistributionTotal)
            ]

    let references =
        if taxon.ReferenceRows.IsEmpty then
            []
        else
            [
                panel
                    "References"
                    (factBlocks true taxon.ReferenceRows
                     @ moreNote (List.length taxon.ReferenceRows) taxon.ReferenceTotal)
            ]

    let media =
        if taxon.MediaRows.IsEmpty then
            []
        else
            [
                panel
                    "Media links"
                    (List.collect mediaBlock taxon.MediaRows
                     @ moreNote (List.length taxon.MediaRows) taxon.MediaTotal)
            ]

    let otherSections =
        [
            for sectionInfo in taxon.OtherSections ->
                panel
                    sectionInfo.Heading
                    (factBlocks false sectionInfo.Rows
                     @ moreNote (List.length sectionInfo.Rows) sectionInfo.TotalRows)
        ]

    layout
        taxon.ScientificName
        (Some dataset)
        ""
        ([
            yield p [ _class "eyebrow" ] [ a [ _href "/species" ] [ encodedText "All taxa" ] ]
            yield h1 [ _class "taxon-title" ] [ encodedText taxon.ScientificName ]
            match taxon.Authorship with
            | Some authorship -> yield p [ _class "authorship" ] [ encodedText authorship ]
            | None -> ()
            if not headerMeta.IsEmpty then
                yield div [ _class "taxon-meta" ] headerMeta
         ]
         @ noticeNodes
         @ classification
         @ commonNames
         @ description
         @ distribution
         @ references
         @ media
         @ otherSections)

let setupView (importCommand: string) =
    layout
        "No plant data yet"
        None
        ""
        [
            h1 [] [ encodedText "No plant data yet" ]
            p [] [ encodedText "No plant data is imported yet." ]
            p [] [ encodedText "Run this command to import a Darwin Core Archive:" ]
            pre [ _class "command" ] [ code [] [ encodedText importCommand ] ]
            p
                []
                [
                    encodedText
                        "The default database is data/plants.db. The website reads that database and never changes it."
                ]
        ]

let brokenView () =
    layout
        "Database cannot be used"
        None
        ""
        [
            h1 [] [ encodedText "The database cannot be used" ]
            p
                []
                [
                    encodedText "The database file cannot be read, or it was made by a different version of fowo."
                ]
            p [] [ encodedText "Import the archive again with the import command:" ]
            pre [ _class "command" ] [ code [] [ encodedText defaultImportCommand ] ]
            p [] [ encodedText "Then refresh this page." ]
        ]

let familyNotFoundView (dataset: DatasetInfo) =
    layout
        "Family not found"
        (Some dataset)
        ""
        [
            h1 [] [ encodedText "Family not found" ]
            p [] [ encodedText "This family was not found in the dataset." ]
            p [] [ a [ _href "/families" ] [ encodedText "Browse all families" ] ]
        ]

let taxonNotFoundView (dataset: DatasetInfo) =
    layout
        "Taxon not found"
        (Some dataset)
        ""
        [
            h1 [] [ encodedText "Taxon not found" ]
            p [] [ encodedText "This taxon was not found in the dataset." ]
            p [] [ a [ _href "/species" ] [ encodedText "Browse all taxa" ] ]
        ]

let pageNotFoundView (dataset: DatasetInfo option) =
    layout
        "Page not found"
        dataset
        ""
        [
            h1 [] [ encodedText "Page not found" ]
            p [] [ encodedText "This page was not found." ]
            p [] [ a [ _href "/" ] [ encodedText "Go to the home page" ] ]
        ]

let css =
    """
:root {
    color-scheme: light;
    --ink: #1d2a22;
    --muted: #57675d;
    --bg: #f6f8f4;
    --card: #ffffff;
    --line: #d7e0d7;
    --accent: #2c6a43;
    --accent-dark: #1f4f31;
    --soft: #eaf2ec;
}
* { box-sizing: border-box; }
html { font-size: 100%; }
body {
    margin: 0;
    font-family: system-ui, -apple-system, "Segoe UI", Roboto, "Helvetica Neue", Arial, sans-serif;
    line-height: 1.55;
    color: var(--ink);
    background: var(--bg);
}
.wrap { width: min(100% - 2rem, 60rem); margin-inline: auto; }
a { color: var(--accent); text-underline-offset: 0.15em; overflow-wrap: anywhere; }
a:hover { color: var(--accent-dark); }
a:focus-visible, button:focus-visible, input:focus-visible {
    outline: 3px solid #8fb89a;
    outline-offset: 2px;
}
.skip-link {
    position: absolute;
    left: -999px;
    top: 0.5rem;
    background: var(--card);
    padding: 0.5rem 0.75rem;
    border-radius: 6px;
    z-index: 10;
}
.skip-link:focus { left: 0.75rem; }
.visually-hidden {
    position: absolute;
    width: 1px;
    height: 1px;
    padding: 0;
    margin: -1px;
    overflow: hidden;
    clip: rect(0, 0, 0, 0);
    white-space: nowrap;
    border: 0;
}
.site-header { background: var(--card); border-bottom: 1px solid var(--line); }
.header-inner {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.65rem 1.25rem;
    padding: 0.8rem 0;
    width: min(100% - 2rem, 60rem);
    margin-inline: auto;
}
.brand {
    font-weight: 700;
    font-size: 1.35rem;
    letter-spacing: 0.02em;
    text-decoration: none;
    color: var(--ink);
}
.main-nav { display: flex; flex-wrap: wrap; gap: 1rem; }
.main-nav a { text-decoration: none; font-weight: 600; }
.main-nav a:hover { text-decoration: underline; }
.search-form {
    display: flex;
    gap: 0.4rem;
    flex: 1 1 14rem;
    min-width: 0;
    max-width: 28rem;
    margin-left: auto;
}
.search-form input {
    flex: 1 1 auto;
    min-width: 0;
    padding: 0.5rem 0.7rem;
    border: 1px solid #a7b7aa;
    border-radius: 6px;
    background: #fff;
    color: var(--ink);
    font: inherit;
}
.search-form button {
    padding: 0.5rem 0.9rem;
    border: 1px solid var(--accent);
    border-radius: 6px;
    background: var(--accent);
    color: #fff;
    font: inherit;
    font-weight: 600;
    cursor: pointer;
}
.search-form button:hover { background: var(--accent-dark); }
main { padding: 2rem 0 3rem; }
h1 {
    font-size: clamp(1.6rem, 4vw, 2.2rem);
    line-height: 1.2;
    margin: 0 0 0.5rem;
    overflow-wrap: anywhere;
}
h2 { font-size: 1.25rem; line-height: 1.3; margin: 0 0 0.75rem; overflow-wrap: anywhere; }
p { margin: 0 0 0.75rem; }
.eyebrow {
    margin: 0 0 0.35rem;
    text-transform: uppercase;
    letter-spacing: 0.08em;
    font-size: 0.78rem;
    font-weight: 700;
    color: var(--muted);
}
.authorship { color: var(--muted); margin: 0 0 0.5rem; }
.taxon-meta, .item-meta {
    display: flex;
    flex-wrap: wrap;
    gap: 0.35rem 0.75rem;
    margin: 0 0 0.75rem;
}
.meta-item {
    display: inline-block;
    padding: 0.15rem 0.5rem;
    border-radius: 999px;
    background: var(--soft);
    color: var(--accent-dark);
    font-size: 0.88rem;
    font-weight: 600;
}
.facts { margin: 0; }
.fact {
    display: grid;
    grid-template-columns: minmax(8rem, 13rem) minmax(0, 1fr);
    gap: 0.25rem 1rem;
    padding: 0.35rem 0;
    border-bottom: 1px solid var(--line);
}
.fact:last-child { border-bottom: 0; }
.fact dt { font-weight: 600; color: var(--muted); overflow-wrap: anywhere; }
.fact dd { margin: 0; min-width: 0; overflow-wrap: anywhere; }
.fact-value { white-space: pre-wrap; overflow-wrap: anywhere; }
.dataset-meta { margin: 1rem 0 1.25rem; }
.stat-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(9rem, 1fr));
    gap: 0.75rem;
    margin: 1.25rem 0;
}
.stat {
    background: var(--card);
    border: 1px solid var(--line);
    border-radius: 8px;
    padding: 0.9rem 1rem;
    display: flex;
    flex-direction: column;
    gap: 0.15rem;
}
.stat-number { font-size: 1.7rem; font-weight: 700; line-height: 1.1; }
.stat-label { color: var(--muted); font-size: 0.92rem; }
.button {
    display: inline-block;
    padding: 0.55rem 1rem;
    border-radius: 6px;
    background: var(--accent);
    color: #fff;
    text-decoration: none;
    font-weight: 600;
}
.button:hover { background: var(--accent-dark); color: #fff; }
.button.secondary { background: var(--card); color: var(--accent); border: 1px solid var(--accent); }
.button.secondary:hover { background: var(--soft); color: var(--accent-dark); }
.home-actions { display: flex; flex-wrap: wrap; gap: 0.75rem; }
.result-count { color: var(--muted); margin-bottom: 1rem; }
.taxon-list { list-style: none; margin: 0; padding: 0; display: grid; gap: 0.75rem; }
.taxon-item {
    background: var(--card);
    border: 1px solid var(--line);
    border-radius: 8px;
    padding: 0.9rem 1rem;
    min-width: 0;
}
.taxon-item-name { font-size: 1.15rem; margin: 0 0 0.25rem; }
.taxon-item-name a { text-decoration: none; }
.taxon-item-name a:hover { text-decoration: underline; }
.taxon-item .authorship { margin-bottom: 0.35rem; }
.common-names-line { color: var(--muted); margin: 0.35rem 0 0; overflow-wrap: anywhere; }
.family-list { list-style: none; margin: 0; padding: 0; display: grid; gap: 0.65rem; }
.family-item {
    background: var(--card);
    border: 1px solid var(--line);
    border-radius: 8px;
    padding: 0.8rem 1rem;
    display: flex;
    flex-wrap: wrap;
    align-items: baseline;
    justify-content: space-between;
    gap: 0.25rem 1rem;
    min-width: 0;
}
.family-item-name { font-size: 1.1rem; margin: 0; }
.family-item-name a { text-decoration: none; }
.family-item-name a:hover { text-decoration: underline; }
.family-count { color: var(--muted); margin: 0; }
.genus-panel .taxon-list { gap: 0; }
.genus-panel .taxon-item {
    border: 0;
    border-top: 1px solid var(--line);
    border-radius: 0;
    padding: 0.65rem 0;
    background: transparent;
}
.genus-panel .taxon-item:last-child { padding-bottom: 0; }
.pager {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.75rem;
    margin-top: 1.25rem;
}
.pager-link {
    padding: 0.35rem 0.75rem;
    border: 1px solid var(--accent);
    border-radius: 6px;
    text-decoration: none;
    font-weight: 600;
}
.pager-link:hover { background: var(--soft); }
.pager-status { color: var(--muted); }
.panel {
    background: var(--card);
    border: 1px solid var(--line);
    border-radius: 8px;
    padding: 1rem 1.1rem;
    margin: 1rem 0;
    min-width: 0;
}
.notice {
    background: var(--soft);
    border-left: 4px solid var(--accent);
    border-radius: 6px;
    padding: 0.7rem 0.9rem;
    margin: 0.75rem 0 1rem;
}
.notice p { margin: 0; overflow-wrap: anywhere; }
.fact-block {
    padding: 0.5rem 0;
    border-bottom: 1px solid var(--line);
}
.fact-block:first-of-type { padding-top: 0; }
.fact-block:last-of-type { border-bottom: 0; padding-bottom: 0; }
.fact-block .fact:last-child { border-bottom: 0; padding-bottom: 0; }
.fact-block .fact:first-child { padding-top: 0; }
.common-name-list { list-style: none; margin: 0; padding: 0; display: grid; gap: 0.4rem; }
.common-name { font-weight: 600; overflow-wrap: anywhere; }
.name-meta { color: var(--muted); margin-left: 0.5rem; font-size: 0.92rem; }
.more-rows { color: var(--muted); font-size: 0.92rem; margin: 0.65rem 0 0; }
.media-link { margin: 0.25rem 0 0.5rem; font-weight: 600; }
.empty-state {
    background: var(--card);
    border: 1px solid var(--line);
    border-radius: 8px;
    padding: 1rem 1.1rem;
}
.empty-state p:last-child { margin-bottom: 0; }
.command {
    background: #1f2a24;
    color: #eef5ef;
    padding: 0.8rem 0.9rem;
    border-radius: 8px;
    overflow-x: auto;
    max-width: 100%;
    font-size: 0.9rem;
    line-height: 1.5;
}
.command code { font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace; white-space: pre; }
.site-footer { border-top: 1px solid var(--line); background: var(--card); color: var(--muted); font-size: 0.9rem; }
.footer-inner { padding: 1rem 0; }
.footer-inner p { margin: 0; overflow-wrap: anywhere; }
@media (max-width: 34rem) {
    .header-inner { padding: 0.7rem 0; }
    .search-form { flex-basis: 100%; max-width: none; margin-left: 0; }
    .fact { grid-template-columns: minmax(0, 1fr); gap: 0; }
    main { padding: 1.5rem 0 2.5rem; }
    .name-meta { display: block; margin-left: 0; }
}
"""
