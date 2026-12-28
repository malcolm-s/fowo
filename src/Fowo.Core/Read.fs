namespace Fowo.Core

open System
open System.Collections.Generic
open System.Globalization
open System.IO
open Microsoft.Data.Sqlite

/// Read-only queries for the website. Every call opens and closes its own connection.
module Read =

    let pageSize = 25
    let sectionLimit = 20

    let private optString (value: obj) =
        match value with
        | :? string as s -> Text.trimmedOption s
        | _ -> None

    let private openReadOnly (dbPath: string) =
        let csb = SqliteConnectionStringBuilder()
        csb.DataSource <- dbPath
        csb.Mode <- SqliteOpenMode.ReadOnly
        csb.Pooling <- false
        csb.DefaultTimeout <- 5
        let conn = new SqliteConnection(csb.ToString())
        conn.Open()
        conn

    let private readTableNames (conn: SqliteConnection) =
        let tables = HashSet<string>(StringComparer.Ordinal)
        use cmd = conn.CreateCommand()
        cmd.CommandText <- "SELECT name FROM sqlite_master WHERE type = 'table'"
        use reader = cmd.ExecuteReader()

        while reader.Read() do
            tables.Add(reader.GetString(0)) |> ignore

        tables

    let private withDb (dbPath: string) (query: SqliteConnection -> 'T) : PageData<'T> =
        if String.IsNullOrWhiteSpace dbPath then
            NoData
        else
            try
                if not (File.Exists dbPath) then
                    NoData
                elif FileInfo(dbPath).Length = 0L then
                    NoData
                else
                    use conn = openReadOnly dbPath
                    let tables = readTableNames conn

                    if tables.Count = 0 then
                        NoData
                    elif not (tables.Contains "meta") then
                        Broken "The database has no meta table (unknown schema)."
                    else
                        let mutable version: string option = None

                        do
                            use cmd = conn.CreateCommand()
                            cmd.CommandText <- "SELECT value FROM meta WHERE key = 'schema_version'"

                            match cmd.ExecuteScalar() with
                            | :? string as v -> version <- Some v
                            | _ -> ()

                        match version with
                        | None -> Broken "The database has no schema version."
                        | Some v when v <> Schema.versionText ->
                            Broken(sprintf "Schema version '%s' is not supported (expected %s)." v Schema.versionText)
                        | Some _ ->
                            let required = [ "dataset"; "taxa"; "vernacular_names"; "taxon_facts" ]

                            match required |> List.tryFind (fun t -> not (tables.Contains t)) with
                            | Some missing -> Broken(sprintf "The database is missing the table '%s'." missing)
                            | None ->
                                let mutable datasetCount = 0L

                                do
                                    use cmd = conn.CreateCommand()
                                    cmd.CommandText <- "SELECT COUNT(*) FROM dataset"
                                    datasetCount <- Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture)

                                if datasetCount = 0L then NoData else Ready(query conn)
            with ex ->
                Broken ex.Message

    let private readDatasetInfo (conn: SqliteConnection) : DatasetInfo =
        use cmd = conn.CreateCommand()

        cmd.CommandText <-
            """
            SELECT title, creators, publication_date, rights, source_archive, imported_at,
                   taxa_count, families_count, common_names_count
            FROM dataset WHERE id = 1
            """

        use reader = cmd.ExecuteReader()

        if not (reader.Read()) then
            raise (InvalidOperationException "The dataset row is missing.")

        {
            Title = reader.GetString(0)
            Creators = optString (reader.GetValue(1))
            PublicationDate = optString (reader.GetValue(2))
            Rights = optString (reader.GetValue(3))
            SourceArchive = reader.GetString(4)
            ImportedAt = reader.GetString(5)
            TaxaCount = int (reader.GetInt64(6))
            FamiliesCount = int (reader.GetInt64(7))
            CommonNamesCount = int (reader.GetInt64(8))
        }

    /// The home page data, or the database state when it is not ready.
    let getHome (dbPath: string) : PageData<DatasetInfo> = withDb dbPath readDatasetInfo

    let private commonNameEntries (conn: SqliteConnection) (taxonId: int64) =
        let entries = ResizeArray<CommonNameEntry>()
        use cmd = conn.CreateCommand()

        cmd.CommandText <-
            "SELECT display_name, language, country FROM vernacular_names WHERE taxon_id = @id ORDER BY sort_order, id"

        cmd.Parameters.AddWithValue("@id", box taxonId) |> ignore
        use reader = cmd.ExecuteReader()

        while reader.Read() do
            entries.Add(
                {
                    Name = reader.GetString(0)
                    Language = optString (reader.GetValue(1))
                    Country = optString (reader.GetValue(2))
                }
            )

        entries

    let private uniqueCommonNames (limit: int) (names: seq<string>) =
        let seen = HashSet<string>()
        let result = ResizeArray<string>()

        for name in names do
            if result.Count < limit && seen.Add(Text.fold name) then
                result.Add(name)

        result |> Seq.toList

    let private taxonListItem
        (conn: SqliteConnection)
        (
            id: int64,
            urlKey: string,
            scientificName: string,
            authorship: string option,
            rank: string option,
            status: string option
        ) : TaxonListItem =
        let commonNames =
            commonNameEntries conn id
            |> Seq.map (fun entry -> entry.Name)
            |> uniqueCommonNames 2

        {
            UrlKey = urlKey
            ScientificName = scientificName
            Authorship = authorship
            Rank = rank
            Status = status
            CommonNames = commonNames
        }

    let private compareFolded (a: string) (b: string) =
        let c = String.Compare(Text.fold a, Text.fold b, StringComparison.Ordinal)
        if c <> 0 then c else String.CompareOrdinal(a, b)

    /// Browse or search taxa. An empty query lists all taxa.
    let getBrowse (dbPath: string) (query: string) (requestedPage: int) : PageData<BrowseData> =
        withDb dbPath (fun conn ->
            let dataset = readDatasetInfo conn
            let cleanedQuery = Text.trim query
            let foldedQuery = Text.fold cleanedQuery
            let searching = foldedQuery <> ""

            let whereSql =
                if searching then
                    " WHERE instr(search_text, @q) > 0"
                else
                    ""

            let total =
                use cmd = conn.CreateCommand()
                cmd.CommandText <- "SELECT COUNT(*) FROM taxa" + whereSql

                if searching then
                    cmd.Parameters.AddWithValue("@q", box foldedQuery) |> ignore

                int (Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture))

            let totalPages = if total = 0 then 1 else (total + pageSize - 1) / pageSize

            let page =
                if requestedPage <= 0 then 1
                elif requestedPage > totalPages then totalPages
                else requestedPage

            let offset = (page - 1) * pageSize

            let baseRows =
                ResizeArray<int64 * string * string * string option * string option * string option>()

            do
                use cmd = conn.CreateCommand()

                cmd.CommandText <-
                    sprintf
                        "SELECT id, url_key, scientific_name, authorship, taxon_rank, taxon_status FROM taxa%s ORDER BY name_folded, page_key LIMIT @limit OFFSET @offset"
                        whereSql

                if searching then
                    cmd.Parameters.AddWithValue("@q", box foldedQuery) |> ignore

                cmd.Parameters.AddWithValue("@limit", box pageSize) |> ignore
                cmd.Parameters.AddWithValue("@offset", box offset) |> ignore
                use reader = cmd.ExecuteReader()

                while reader.Read() do
                    baseRows.Add(
                        (reader.GetInt64(0),
                         reader.GetString(1),
                         reader.GetString(2),
                         optString (reader.GetValue(3)),
                         optString (reader.GetValue(4)),
                         optString (reader.GetValue(5)))
                    )

            let items = baseRows |> Seq.map (taxonListItem conn) |> Seq.toList

            {
                Dataset = dataset
                Results =
                    {
                        Query = cleanedQuery
                        Page = page
                        TotalPages = totalPages
                        TotalCount = total
                        Items = items
                    }
            })

    let private loadFamilyList (conn: SqliteConnection) : FamilyListItem list =
        let rows = ResizeArray<string * int>()
        use cmd = conn.CreateCommand()

        cmd.CommandText <- "SELECT family, COUNT(*) FROM taxa WHERE family IS NOT NULL AND family <> '' GROUP BY family"

        use reader = cmd.ExecuteReader()

        while reader.Read() do
            rows.Add((reader.GetString(0), int (reader.GetInt64(1))))

        rows
        |> Seq.map (fun (name, count) ->
            {
                Name = name
                UrlKey = Text.urlKey name
                TaxonCount = count
            })
        |> Seq.sortWith (fun a b -> compareFolded a.Name b.Name)
        |> Seq.toList

    /// The families list, with taxon counts.
    let getFamilies (dbPath: string) : PageData<FamilyListData> =
        withDb dbPath (fun conn ->
            let dataset = readDatasetInfo conn
            let families = loadFamilyList conn

            {
                Dataset = dataset
                Families =
                    {
                        Items = families
                        TotalCount = families.Length
                    }
            })

    let private loadFamilyPage (conn: SqliteConnection) (family: FamilyListItem) : FamilyPage =
        let rows =
            ResizeArray<int64 * string * string * string option * string option * string option * string option>()

        use cmd = conn.CreateCommand()

        cmd.CommandText <-
            """
            SELECT id, url_key, scientific_name, authorship, taxon_rank, taxon_status, genus
            FROM taxa WHERE family = @family ORDER BY name_folded, page_key
            """

        cmd.Parameters.AddWithValue("@family", box family.Name) |> ignore
        use reader = cmd.ExecuteReader()

        while reader.Read() do
            rows.Add(
                (reader.GetInt64(0),
                 reader.GetString(1),
                 reader.GetString(2),
                 optString (reader.GetValue(3)),
                 optString (reader.GetValue(4)),
                 optString (reader.GetValue(5)),
                 optString (reader.GetValue(6)))
            )

        let genera =
            rows
            |> Seq.groupBy (fun (_, _, _, _, _, _, genus) -> genus)
            |> Seq.map (fun (genus, groupRows) ->
                {
                    Genus = genus
                    Taxa =
                        groupRows
                        |> Seq.map (fun (id, urlKey, scientificName, authorship, rank, status, _) ->
                            taxonListItem conn (id, urlKey, scientificName, authorship, rank, status))
                        |> Seq.toList
                })
            |> Seq.sortWith (fun a b ->
                match a.Genus, b.Genus with
                | None, None -> 0
                | None, _ -> 1
                | _, None -> -1
                | Some ga, Some gb -> compareFolded ga gb)
            |> Seq.toList

        {
            Name = family.Name
            UrlKey = family.UrlKey
            TaxonCount = rows.Count
            Genera = genera
        }

    /// One family page grouped by genus, or None when the family key is unknown.
    let getFamily (dbPath: string) (urlKey: string) : PageData<FamilyData> =
        withDb dbPath (fun conn ->
            let dataset = readDatasetInfo conn

            let family =
                loadFamilyList conn
                |> List.tryFind (fun item -> item.UrlKey = urlKey)
                |> Option.map (loadFamilyPage conn)

            { Dataset = dataset; Family = family })

    let private findTaxonByPageKey (conn: SqliteConnection) (pageKey: string) =
        use cmd = conn.CreateCommand()
        cmd.CommandText <- "SELECT scientific_name, url_key FROM taxa WHERE page_key = @key LIMIT 1"
        cmd.Parameters.AddWithValue("@key", box pageKey) |> ignore
        use reader = cmd.ExecuteReader()

        if reader.Read() then
            Some(reader.GetString(0), reader.GetString(1))
        else
            None

    let private loadFactGroups (conn: SqliteConnection) (taxonId: int64) =
        let raw = Dictionary<string, ResizeArray<int * Fact>>()

        do
            use cmd = conn.CreateCommand()

            cmd.CommandText <-
                "SELECT section, row_num, field_label, value FROM taxon_facts WHERE taxon_id = @id ORDER BY section, row_num, id"

            cmd.Parameters.AddWithValue("@id", box taxonId) |> ignore
            use reader = cmd.ExecuteReader()

            while reader.Read() do
                let section = reader.GetString(0)
                let rowNum = reader.GetInt32(1)

                let fact =
                    {
                        Label = reader.GetString(2)
                        Value = reader.GetString(3)
                    }

                let list =
                    match raw.TryGetValue(section) with
                    | true, existing -> existing
                    | _ ->
                        let created = ResizeArray<int * Fact>()
                        raw[section] <- created
                        created

                list.Add((rowNum, fact))

        let grouped = Dictionary<string, Fact list list>(StringComparer.Ordinal)

        for kv in raw do
            let rows =
                kv.Value
                |> Seq.groupBy (fun (rowNum, _) -> rowNum)
                |> Seq.map (fun (_, facts) -> facts |> Seq.map snd |> Seq.toList)
                |> Seq.filter (fun facts -> not facts.IsEmpty)
                |> Seq.toList

            grouped[kv.Key] <- rows

        grouped

    let private loadTaxon (conn: SqliteConnection) (urlKey: string) : TaxonPage option =
        let taxonRow =
            use cmd = conn.CreateCommand()

            cmd.CommandText <-
                """
                SELECT id, page_key, url_key, scientific_name, authorship, taxon_rank, taxon_status,
                       accepted_id, accepted_literal, kingdom, phylum, class_name, taxon_order, family, genus
                FROM taxa WHERE url_key = @key LIMIT 1
                """

            cmd.Parameters.AddWithValue("@key", box urlKey) |> ignore
            use reader = cmd.ExecuteReader()

            if reader.Read() then
                Some(
                    reader.GetInt64(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    optString (reader.GetValue(4)),
                    optString (reader.GetValue(5)),
                    optString (reader.GetValue(6)),
                    optString (reader.GetValue(7)),
                    optString (reader.GetValue(8)),
                    optString (reader.GetValue(9)),
                    optString (reader.GetValue(10)),
                    optString (reader.GetValue(11)),
                    optString (reader.GetValue(12)),
                    optString (reader.GetValue(13)),
                    optString (reader.GetValue(14))
                )
            else
                None

        match taxonRow with
        | None -> None
        | Some(taxonId,
               pageKey,
               storedUrlKey,
               scientificName,
               authorship,
               rank,
               status,
               acceptedId,
               acceptedLiteral,
               kingdom,
               phylum,
               className,
               taxonOrder,
               family,
               genus) ->
            let acceptedNotice =
                match acceptedId with
                | Some aid when aid = pageKey -> NoAcceptedNotice
                | Some aid ->
                    match findTaxonByPageKey conn aid with
                    | Some(targetName, targetUrlKey) -> AcceptedLink(targetName, targetUrlKey)
                    | None ->
                        match acceptedLiteral with
                        | Some literal -> AcceptedMissing literal
                        | None -> AcceptedMissing aid
                | None ->
                    match acceptedLiteral with
                    | Some literal -> AcceptedMissing literal
                    | None -> NoAcceptedNotice

            let classification =
                [
                    "Kingdom", kingdom
                    "Phylum", phylum
                    "Class", className
                    "Order", taxonOrder
                    "Family", family
                    "Genus", genus
                ]
                |> List.choose (fun (label, value) -> value |> Option.map (fun v -> label, v))

            let familyRef =
                family
                |> Option.map (fun name ->
                    {
                        Name = name
                        UrlKey = Text.urlKey name
                    })

            let commonEntries = commonNameEntries conn taxonId
            let commonTotal = commonEntries.Count
            let commonShown = commonEntries |> Seq.truncate sectionLimit |> Seq.toList

            let grouped = loadFactGroups conn taxonId

            let sectionInfo (heading: string) =
                match grouped.TryGetValue(heading) with
                | true, rows ->
                    {
                        Heading = heading
                        Rows = rows |> List.truncate sectionLimit
                        TotalRows = rows.Length
                    }
                | _ ->
                    {
                        Heading = heading
                        Rows = []
                        TotalRows = 0
                    }

            let description = sectionInfo "Description"
            let distribution = sectionInfo "Distribution"
            let references = sectionInfo "References"
            let media = sectionInfo "Media links"

            let knownSections =
                set [ "Description"; "Distribution"; "References"; "Media links"; "Common names" ]

            let compareHeading (a: string) (b: string) =
                let c = String.Compare(a, b, StringComparison.OrdinalIgnoreCase)
                if c <> 0 then c else String.CompareOrdinal(a, b)

            let otherSections =
                grouped.Keys
                |> Seq.filter (fun heading -> not (knownSections.Contains heading))
                |> Seq.sortWith compareHeading
                |> Seq.map sectionInfo
                |> Seq.filter (fun section -> section.TotalRows > 0)
                |> Seq.toList

            Some
                {
                    UrlKey = storedUrlKey
                    ScientificName = scientificName
                    Authorship = authorship
                    Rank = rank
                    Status = status
                    AcceptedNotice = acceptedNotice
                    Family = familyRef
                    Classification = classification
                    CommonNames = commonShown
                    CommonNamesTotal = commonTotal
                    DescriptionRows = description.Rows
                    DescriptionTotal = description.TotalRows
                    DistributionRows = distribution.Rows
                    DistributionTotal = distribution.TotalRows
                    ReferenceRows = references.Rows
                    ReferenceTotal = references.TotalRows
                    MediaRows = media.Rows
                    MediaTotal = media.TotalRows
                    OtherSections = otherSections
                }

    /// One taxon page, or None when the key is unknown.
    let getTaxon (dbPath: string) (urlKey: string) : PageData<TaxonData> =
        withDb dbPath (fun conn ->
            let dataset = readDatasetInfo conn
            let taxon = loadTaxon conn urlKey
            { Dataset = dataset; Taxon = taxon })
