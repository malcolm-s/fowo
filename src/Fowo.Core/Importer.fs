namespace Fowo.Core

open System
open System.Collections.Generic
open System.Globalization
open System.IO
open System.IO.Compression
open System.Text
open CsvHelper
open Microsoft.Data.Sqlite

/// Imports one taxon-core Darwin Core Archive into one SQLite database.
module Importer =

    exception ImportFailure of string

    let private fail (message: string) : 'a = raise (ImportFailure message)

    let private sqliteBusy (ex: SqliteException) =
        ex.SqliteErrorCode = 5 || ex.SqliteErrorCode = 6

    let private optObj (value: string option) : obj =
        match value with
        | Some v -> box v
        | None -> box DBNull.Value

    let private openConnection (fullDbPath: string) =
        let csb = SqliteConnectionStringBuilder()
        csb.DataSource <- fullDbPath
        csb.Mode <- SqliteOpenMode.ReadWriteCreate
        csb.Pooling <- false
        csb.DefaultTimeout <- 2
        let conn = new SqliteConnection(csb.ToString())
        conn.Open()
        conn

    let private makeCmd (conn: SqliteConnection) (tx: SqliteTransaction) (sql: string) =
        let cmd = conn.CreateCommand()
        cmd.CommandText <- sql
        cmd.Transaction <- tx
        cmd

    let private addParams (cmd: SqliteCommand) (names: string list) =
        for name in names do
            cmd.Parameters.AddWithValue(name, box DBNull.Value) |> ignore

    let private fieldValue (row: string[]) (field: FieldSpec) =
        match field.Index with
        | Some i ->
            let cell = if i < row.Length then Text.trim row[i] else ""
            if cell <> "" then Some cell else field.Default
        | None -> field.Default

    let private forEachRow (zip: ZipArchive) (spec: TableSpec) (onRow: int -> string[] -> unit) =
        let entry = zip.GetEntry(spec.Location)

        if isNull entry then
            fail (sprintf "%s: the data file was not found in the archive." spec.Location)

        let settings = spec.Settings

        let options =
            CsvReaderOptions(
                Separator = Nullable settings.Delimiter,
                Quote = (settings.Quote |> Option.defaultValue '"'),
                Mode =
                    (if settings.Quote.IsSome then
                         CsvMode.Rfc4180
                     else
                         CsvMode.NoEscape),
                HasHeader = false,
                SkipLines = settings.IgnoreHeaderLines,
                SkipEmptyLines = true,
                TrackLineNumbers = true,
                AllowLineBreaksInQuotes = true,
                MalformedData = CsvMalformedDataHandling.Throw,
                FieldCountMismatch = CsvFieldCountHandling.Allow,
                IncludeValuesInExceptions = false
            )

        try
            use stream = entry.Open()
            use sr = new StreamReader(stream, settings.Encoding, true, 65536)
            use csv = CsvReader.Create(sr, options, true)

            while csv.Read() do
                let row = csv.Current
                let rowNumber = int row.RowNumber

                if row.FieldCount <= spec.MaxIndex then
                    fail (
                        sprintf
                            "%s row %d: expected at least %d columns but found %d."
                            spec.Location
                            rowNumber
                            (spec.MaxIndex + 1)
                            row.FieldCount
                    )

                onRow rowNumber (row.ToArray())
        with
        | ImportFailure _ -> reraise ()
        | :? CsvFormatException as ex ->
            let line =
                if ex.LineNumber > 0L then
                    ex.LineNumber
                else
                    ex.RecordNumber

            fail (
                sprintf
                    "%s line %d: the row is not valid delimited text. %s"
                    spec.Location
                    line
                    (Text.collapseWhitespace ex.Message)
            )
        | :? DecoderFallbackException ->
            fail (sprintf "%s: the file is not valid %s text." spec.Location settings.EncodingName)
        | :? IOException as ex ->
            fail (sprintf "%s: the file could not be read. %s" spec.Location (Text.collapseWhitespace ex.Message))

    let private recognizedCoreTerms =
        set
            [
                "taxonID"
                "scientificName"
                "scientificNameAuthorship"
                "taxonRank"
                "taxonomicStatus"
                "acceptedNameUsageID"
                "acceptedNameUsage"
                "kingdom"
                "phylum"
                "class"
                "order"
                "family"
                "genus"
                "vernacularName"
            ]

    /// Write all rows inside the open transaction. The caller commits or rolls back.
    let private finishImportIntoTransaction
        (zip: ZipArchive)
        (spec: ArchiveSpec)
        (metadataRead: MetadataRead)
        (conn: SqliteConnection)
        (tx: SqliteTransaction)
        (archiveDisplay: string)
        (databasePath: string)
        : ImportSummary =

        let warningExamples = ResizeArray<string>()
        let mutable warningCount = 0

        let addWarning (message: string) =
            warningCount <- warningCount + 1

            if warningExamples.Count < 10 then
                warningExamples.Add(message)

        for w in metadataRead.Warnings do
            addWarning w

        let exec (sql: string) =
            use cmd = makeCmd conn tx sql
            cmd.ExecuteNonQuery() |> ignore

        // Schema.
        exec Schema.metaTable

        let existingVersion =
            use cmd = makeCmd conn tx "SELECT value FROM meta WHERE key = @key"
            cmd.Parameters.AddWithValue("@key", box "schema_version") |> ignore

            match cmd.ExecuteScalar() with
            | :? string as v -> Some v
            | _ -> None

        let sameVersion = existingVersion = Some Schema.versionText

        if not sameVersion then
            for sql in Schema.dropTables do
                exec sql

            exec "DELETE FROM meta WHERE key = 'schema_version'"

        for sql in Schema.createTables do
            exec sql

        if sameVersion then
            exec "DELETE FROM taxon_facts"
            exec "DELETE FROM vernacular_names"
            exec "DELETE FROM taxa"
            exec "DELETE FROM dataset"

        use versionCmd =
            makeCmd
                conn
                tx
                "INSERT INTO meta (key, value) VALUES ('schema_version', @v) ON CONFLICT(key) DO UPDATE SET value = excluded.value"

        versionCmd.Parameters.AddWithValue("@v", box Schema.versionText) |> ignore
        versionCmd.ExecuteNonQuery() |> ignore

        // Prepared statements.
        let insertTaxonCmd =
            makeCmd
                conn
                tx
                """
                INSERT INTO taxa (
                    id, core_key, page_key, url_key, scientific_name, authorship,
                    taxon_rank, taxon_status, accepted_id, accepted_literal,
                    kingdom, phylum, class_name, taxon_order, family, genus,
                    name_folded, search_text
                ) VALUES (
                    @id, @core_key, @page_key, @url_key, @scientific_name, @authorship,
                    @taxon_rank, @taxon_status, @accepted_id, @accepted_literal,
                    @kingdom, @phylum, @class_name, @taxon_order, @family, @genus,
                    @name_folded, @search_text
                )
            """

        addParams
            insertTaxonCmd
            [
                "@id"
                "@core_key"
                "@page_key"
                "@url_key"
                "@scientific_name"
                "@authorship"
                "@taxon_rank"
                "@taxon_status"
                "@accepted_id"
                "@accepted_literal"
                "@kingdom"
                "@phylum"
                "@class_name"
                "@taxon_order"
                "@family"
                "@genus"
                "@name_folded"
                "@search_text"
            ]

        insertTaxonCmd.Prepare()

        let updateSearchCmd =
            makeCmd conn tx "UPDATE taxa SET search_text = search_text || char(10) || @folded WHERE id = @id"

        addParams updateSearchCmd [ "@folded"; "@id" ]
        updateSearchCmd.Prepare()

        let insertVernCmd =
            makeCmd
                conn
                tx
                """
                INSERT INTO vernacular_names (taxon_id, display_name, folded_name, language, country, sort_order)
                VALUES (@taxon_id, @display_name, @folded_name, @language, @country, @sort_order)
            """

        addParams
            insertVernCmd
            [
                "@taxon_id"
                "@display_name"
                "@folded_name"
                "@language"
                "@country"
                "@sort_order"
            ]

        insertVernCmd.Prepare()

        let insertFactCmd =
            makeCmd
                conn
                tx
                """
                INSERT INTO taxon_facts (taxon_id, section, row_num, field_label, value)
                VALUES (@taxon_id, @section, @row_num, @field_label, @value)
            """

        addParams insertFactCmd [ "@taxon_id"; "@section"; "@row_num"; "@field_label"; "@value" ]
        insertFactCmd.Prepare()

        let seenCommon = HashSet<int * string>()
        let nextSortOrder = Dictionary<int, int>()
        let sectionRowCounts = Dictionary<string, int>()

        let nextNumber (counts: Dictionary<'K, int>) (key: 'K) =
            let n =
                match counts.TryGetValue key with
                | true, n -> n
                | _ -> 0

            counts[key] <- n + 1
            n

        let nextSectionRow (taxonId: int) (section: string) =
            nextNumber sectionRowCounts (string taxonId + "\u0001" + section)

        let addCommonName (taxonId: int) (name: string) (language: string option) (country: string option) =
            let display = Text.trim name

            if display <> "" then
                let folded = Text.fold display
                let sortOrder = nextNumber nextSortOrder taxonId
                insertVernCmd.Parameters["@taxon_id"].Value <- box taxonId
                insertVernCmd.Parameters["@display_name"].Value <- box display
                insertVernCmd.Parameters["@folded_name"].Value <- box folded
                insertVernCmd.Parameters["@language"].Value <- optObj language
                insertVernCmd.Parameters["@country"].Value <- optObj country
                insertVernCmd.Parameters["@sort_order"].Value <- box sortOrder
                insertVernCmd.ExecuteNonQuery() |> ignore

                if seenCommon.Add((taxonId, folded)) then
                    updateSearchCmd.Parameters["@folded"].Value <- box folded
                    updateSearchCmd.Parameters["@id"].Value <- box taxonId
                    updateSearchCmd.ExecuteNonQuery() |> ignore

        let insertFact (taxonId: int) (section: string) (rowNum: int) (label: string) (value: string) =
            insertFactCmd.Parameters["@taxon_id"].Value <- box taxonId
            insertFactCmd.Parameters["@section"].Value <- box section
            insertFactCmd.Parameters["@row_num"].Value <- box rowNum
            insertFactCmd.Parameters["@field_label"].Value <- box label
            insertFactCmd.Parameters["@value"].Value <- box value
            insertFactCmd.ExecuteNonQuery() |> ignore

        // Core taxa.
        let core = spec.Core
        let coreKeys = Dictionary<string, int * string>()
        let coreSeen = Dictionary<string, int>()
        let pageSeen = Dictionary<string, int>()
        let mutable coreRows = 0

        let parseCoreRow (rowNumber: int) (row: string[]) =
            let coreKey = Text.trim row[core.KeyIndex]

            if coreKey = "" then
                fail (sprintf "%s row %d: the core ID is empty." core.Location rowNumber)

            let values =
                core.Fields
                |> List.choose (fun f -> fieldValue row f |> Option.map (fun v -> f, v))

            let first term =
                values
                |> List.tryPick (fun (f, v) -> if f.TermLocal = term then Some v else None)

            let scientific = first "scientificName" |> Option.defaultValue ""

            if scientific = "" then
                fail (sprintf "%s row %d: scientificName is empty." core.Location rowNumber)

            match coreSeen.TryGetValue(coreKey) with
            | true, firstRow ->
                fail (sprintf "%s: duplicate core key '%s' at rows %d and %d." core.Location coreKey firstRow rowNumber)
            | _ -> ()

            let pageKey =
                match first "taxonID" with
                | Some v -> v
                | None -> coreKey

            match pageSeen.TryGetValue(pageKey) with
            | true, firstRow ->
                fail (sprintf "%s: duplicate page key '%s' at rows %d and %d." core.Location pageKey firstRow rowNumber)
            | _ -> ()

            let urlKey = Text.urlKey pageKey
            let authorship = first "scientificNameAuthorship"
            let rank = first "taxonRank"
            let status = first "taxonomicStatus"
            let acceptedId = first "acceptedNameUsageID"
            let acceptedLiteral = first "acceptedNameUsage"
            let kingdom = first "kingdom"
            let phylum = first "phylum"
            let className = first "class"
            let taxonOrder = first "order"
            let family = first "family"
            let genus = first "genus"
            let vernacular = first "vernacularName"
            let foldedName = Text.fold scientific
            let taxonId = coreRows + 1

            insertTaxonCmd.Parameters["@id"].Value <- box taxonId
            insertTaxonCmd.Parameters["@core_key"].Value <- box coreKey
            insertTaxonCmd.Parameters["@page_key"].Value <- box pageKey
            insertTaxonCmd.Parameters["@url_key"].Value <- box urlKey
            insertTaxonCmd.Parameters["@scientific_name"].Value <- box scientific
            insertTaxonCmd.Parameters["@authorship"].Value <- optObj authorship
            insertTaxonCmd.Parameters["@taxon_rank"].Value <- optObj rank
            insertTaxonCmd.Parameters["@taxon_status"].Value <- optObj status
            insertTaxonCmd.Parameters["@accepted_id"].Value <- optObj acceptedId
            insertTaxonCmd.Parameters["@accepted_literal"].Value <- optObj acceptedLiteral
            insertTaxonCmd.Parameters["@kingdom"].Value <- optObj kingdom
            insertTaxonCmd.Parameters["@phylum"].Value <- optObj phylum
            insertTaxonCmd.Parameters["@class_name"].Value <- optObj className
            insertTaxonCmd.Parameters["@taxon_order"].Value <- optObj taxonOrder
            insertTaxonCmd.Parameters["@family"].Value <- optObj family
            insertTaxonCmd.Parameters["@genus"].Value <- optObj genus
            insertTaxonCmd.Parameters["@name_folded"].Value <- box foldedName
            insertTaxonCmd.Parameters["@search_text"].Value <- box foldedName
            insertTaxonCmd.ExecuteNonQuery() |> ignore

            coreSeen[coreKey] <- rowNumber
            pageSeen[pageKey] <- rowNumber
            coreKeys[coreKey] <- (taxonId, pageKey)
            coreRows <- coreRows + 1

            match vernacular with
            | Some name -> addCommonName taxonId name None None
            | None -> ()

            for (field, value) in values do
                if not (recognizedCoreTerms.Contains field.TermLocal) then
                    insertFact taxonId "Taxon" 0 field.Label value

        forEachRow zip core parseCoreRow

        if coreRows = 0 then
            fail (sprintf "%s: the archive has no taxa." core.Location)

        // Extensions.
        let mutable extensionRowsStored = 0

        for ext in spec.Extensions do
            let section = Meta.sectionHeading ext.RowTypeLocal
            let isVernacular = ext.RowTypeLocal = "VernacularName"
            let mutable dataRows = 0

            forEachRow zip ext (fun rowNumber row ->
                dataRows <- dataRows + 1
                let coreKey = Text.trim row[ext.KeyIndex]

                if coreKey = "" then
                    addWarning (sprintf "%s row %d: the core ID is empty; the row was skipped." ext.Location rowNumber)
                else
                    match coreKeys.TryGetValue(coreKey) with
                    | false, _ ->
                        addWarning (
                            sprintf
                                "%s row %d: core ID '%s' is not in the core; the row was skipped."
                                ext.Location
                                rowNumber
                                coreKey
                        )
                    | true, (taxonId, _) ->
                        let values =
                            ext.Fields
                            |> List.choose (fun f ->
                                if f.Index = Some ext.KeyIndex then
                                    None
                                else
                                    fieldValue row f |> Option.map (fun v -> f, v))

                        if isVernacular then
                            let first term =
                                values
                                |> List.tryPick (fun (f, v) -> if f.TermLocal = term then Some v else None)

                            match first "vernacularName" with
                            | Some name ->
                                let language = first "language"

                                let country =
                                    match first "country" with
                                    | Some c -> Some c
                                    | None -> first "countryCode"

                                addCommonName taxonId name language country
                            | None -> ()
                        elif not values.IsEmpty then
                            let rowNum = nextSectionRow taxonId section

                            for (field, value) in values do
                                insertFact taxonId section rowNum field.Label value

                        extensionRowsStored <- extensionRowsStored + 1)

            let hasDeclaredColumns =
                ext.Fields |> List.exists (fun f -> f.Index.IsSome || f.Default.IsSome)

            if dataRows = 0 && hasDeclaredColumns then
                addWarning (
                    sprintf "%s: the extension has no data rows; declared columns were not stored." ext.Location
                )

        // Counts and dataset row.
        let scalarInt (sql: string) =
            use cmd = makeCmd conn tx sql

            match cmd.ExecuteScalar() with
            | :? int64 as n -> int n
            | :? int as n -> n
            | _ -> 0

        let linkedSynonyms =
            scalarInt
                """
                SELECT COUNT(*) FROM taxa a
                WHERE a.accepted_id IS NOT NULL
                  AND a.accepted_id <> a.page_key
                  AND EXISTS (SELECT 1 FROM taxa b WHERE b.page_key = a.accepted_id)
            """

        let commonNames =
            scalarInt "SELECT COUNT(*) FROM (SELECT DISTINCT taxon_id, folded_name FROM vernacular_names)"

        let families =
            scalarInt
                "SELECT COUNT(*) FROM (SELECT DISTINCT family FROM taxa WHERE family IS NOT NULL AND family <> '')"

        let importedAt =
            DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)

        let title = metadataRead.Metadata.Title |> Option.defaultValue archiveDisplay

        let datasetCmd =
            makeCmd
                conn
                tx
                """
                INSERT INTO dataset (
                    id, title, creators, publication_date, rights, source_archive, imported_at,
                    taxa_count, linked_synonyms_count, common_names_count, families_count,
                    extension_rows_count, warning_count
                ) VALUES (
                    1, @title, @creators, @publication_date, @rights, @source_archive, @imported_at,
                    @taxa_count, @linked_synonyms_count, @common_names_count, @families_count,
                    @extension_rows_count, @warning_count
                )
            """

        addParams
            datasetCmd
            [
                "@title"
                "@creators"
                "@publication_date"
                "@rights"
                "@source_archive"
                "@imported_at"
                "@taxa_count"
                "@linked_synonyms_count"
                "@common_names_count"
                "@families_count"
                "@extension_rows_count"
                "@warning_count"
            ]

        datasetCmd.Parameters["@title"].Value <- box title
        datasetCmd.Parameters["@creators"].Value <- optObj metadataRead.Metadata.Creators
        datasetCmd.Parameters["@publication_date"].Value <- optObj metadataRead.Metadata.PublicationDate
        datasetCmd.Parameters["@rights"].Value <- optObj metadataRead.Metadata.Rights
        datasetCmd.Parameters["@source_archive"].Value <- box archiveDisplay
        datasetCmd.Parameters["@imported_at"].Value <- box importedAt
        datasetCmd.Parameters["@taxa_count"].Value <- box coreRows
        datasetCmd.Parameters["@linked_synonyms_count"].Value <- box linkedSynonyms
        datasetCmd.Parameters["@common_names_count"].Value <- box commonNames
        datasetCmd.Parameters["@families_count"].Value <- box families
        datasetCmd.Parameters["@extension_rows_count"].Value <- box extensionRowsStored
        datasetCmd.Parameters["@warning_count"].Value <- box warningCount
        datasetCmd.ExecuteNonQuery() |> ignore

        {
            ArchiveName = archiveDisplay
            DatabasePath = databasePath
            Taxa = coreRows
            LinkedSynonyms = linkedSynonyms
            CommonNames = commonNames
            ExtensionRows = extensionRowsStored
            WarningCount = warningCount
            Warnings = warningExamples |> Seq.toList
            ImportedAt = importedAt
        }

    let private cleanup (zip: ZipArchive) (conn: SqliteConnection) (tx: SqliteTransaction) =
        if not (isNull tx) then
            tx.Dispose()

        if not (isNull conn) then
            conn.Dispose()

        if not (isNull zip) then
            zip.Dispose()

    /// Import an archive into a database. A failed import leaves the old data unchanged.
    let runImport (archivePath: string) (databasePath: string) : ImportOutcome =
        let archiveDisplay =
            if String.IsNullOrWhiteSpace archivePath then
                ""
            else
                Path.GetFileName(archivePath)

        let mutable zip: ZipArchive = null
        let mutable conn: SqliteConnection = null
        let mutable tx: SqliteTransaction = null

        let rollback () =
            if not (isNull tx) then
                (try
                    tx.Rollback()
                 with _ ->
                     ())

        try
            try
                if String.IsNullOrWhiteSpace archivePath then
                    fail "No archive path was given."

                if not (File.Exists archivePath) then
                    fail (sprintf "Archive file '%s' was not found." archivePath)

                try
                    zip <- ZipFile.OpenRead(archivePath)
                with
                | :? InvalidDataException -> fail (sprintf "'%s' is not a ZIP archive." archivePath)
                | :? IOException as ex ->
                    fail (sprintf "'%s' could not be read. %s" archivePath (Text.collapseWhitespace ex.Message))

                let spec =
                    match Meta.parse zip with
                    | Ok s -> s
                    | Error e -> fail e

                let metadataRead = Metadata.read zip spec

                if String.IsNullOrWhiteSpace databasePath then
                    fail "No database path was given."

                let fullDbPath = Path.GetFullPath(databasePath)

                try
                    let parent = Path.GetDirectoryName(fullDbPath)

                    if not (String.IsNullOrEmpty parent) then
                        Directory.CreateDirectory(parent) |> ignore
                with ex ->
                    fail (
                        sprintf
                            "Cannot create the database folder for '%s'. %s"
                            databasePath
                            (Text.collapseWhitespace ex.Message)
                    )

                try
                    conn <- openConnection fullDbPath
                    use busyCmd = conn.CreateCommand()
                    busyCmd.CommandText <- "PRAGMA busy_timeout = 2000"
                    busyCmd.ExecuteNonQuery() |> ignore
                    use walCmd = conn.CreateCommand()
                    walCmd.CommandText <- "PRAGMA journal_mode = WAL"
                    walCmd.ExecuteScalar() |> ignore
                    tx <- conn.BeginTransaction(false)
                with
                | :? SqliteException as ex when sqliteBusy ex ->
                    fail "Another import is already running on this database. The database is busy."
                | :? SqliteException as ex ->
                    fail (
                        sprintf
                            "The database '%s' could not be opened. %s"
                            databasePath
                            (Text.collapseWhitespace ex.Message)
                    )

                let summary =
                    finishImportIntoTransaction zip spec metadataRead conn tx archiveDisplay databasePath

                tx.Commit()
                tx.Dispose()
                tx <- null
                ImportSucceeded summary
            with
            | ImportFailure message ->
                rollback ()
                ImportFailed message
            | :? SqliteException as ex when sqliteBusy ex ->
                rollback ()
                ImportFailed "Another import is already running on this database. The database is busy."
            | :? SqliteException as ex ->
                rollback ()
                ImportFailed(sprintf "The database could not be updated. %s" (Text.collapseWhitespace ex.Message))
            | ex ->
                rollback ()
                ImportFailed(sprintf "The import failed. %s" (Text.collapseWhitespace ex.Message))
        finally
            cleanup zip conn tx

    /// Format the success summary shown by the command-line tool.
    let formatSummary (summary: ImportSummary) =
        let sb = StringBuilder()
        let line (s: string) = sb.AppendLine(s) |> ignore
        line (sprintf "Imported %s into %s" summary.ArchiveName summary.DatabasePath)
        line (sprintf "  Taxa: %d" summary.Taxa)
        line (sprintf "  Linked synonyms: %d" summary.LinkedSynonyms)
        line (sprintf "  Common names: %d" summary.CommonNames)
        line (sprintf "  Extension rows: %d" summary.ExtensionRows)

        if summary.WarningCount > 0 then
            line (sprintf "  Warnings: %d" summary.WarningCount)

        line (sprintf "  Imported at: %s UTC" summary.ImportedAt)

        if summary.WarningCount > 0 then
            sb.AppendLine() |> ignore
            let shown = summary.Warnings |> List.truncate 5

            for warning in shown do
                line (sprintf "Warning: %s" warning)

            if summary.WarningCount > shown.Length then
                line (sprintf "... and %d more warnings." (summary.WarningCount - shown.Length))

        sb.ToString().TrimEnd('\r', '\n') + "\n"
