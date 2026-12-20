namespace Fowo.Core

open System
open System.Globalization
open System.IO
open System.IO.Compression
open System.Text
open System.Xml
open System.Xml.Linq

type TableSettings =
    {
        EncodingName: string
        Encoding: Encoding
        Delimiter: char
        Quote: char option
        IgnoreHeaderLines: int
    }

type FieldSpec =
    {
        Index: int option
        Default: string option
        TermLocal: string
        Label: string
    }

type TableSpec =
    {
        Settings: TableSettings
        Location: string
        RowTypeLocal: string
        KeyIndex: int
        Fields: FieldSpec list
        MaxIndex: int
    }

type ArchiveSpec =
    {
        Core: TableSpec
        Extensions: TableSpec list
        MetadataLocation: string option
    }

/// Reads and checks meta.xml. All errors are fatal and return a clear message.
module Meta =

    let private localName (el: XElement) = el.Name.LocalName

    let private attrLocal (el: XElement) (name: string) =
        el.Attributes()
        |> Seq.tryFind (fun a -> a.Name.LocalName = name)
        |> Option.map (fun a -> a.Value)

    /// Turn the escape sequences used in meta.xml settings into real characters.
    let private unescapeSetting (value: string) =
        let sb = StringBuilder(value.Length)
        let mutable i = 0

        while i < value.Length do
            if value[i] = '\\' && i + 1 < value.Length then
                match value[i + 1] with
                | 't' ->
                    sb.Append('\t') |> ignore
                    i <- i + 2
                | 'n' ->
                    sb.Append('\n') |> ignore
                    i <- i + 2
                | 'r' ->
                    sb.Append('\r') |> ignore
                    i <- i + 2
                | '\\' ->
                    sb.Append('\\') |> ignore
                    i <- i + 2
                | '0' ->
                    sb.Append('\000') |> ignore
                    i <- i + 2
                | c ->
                    sb.Append('\\').Append(c) |> ignore
                    i <- i + 2
            else
                sb.Append(value[i]) |> ignore
                i <- i + 1

        sb.ToString()

    let private strictEncoding (name: string) : Result<Encoding, string> =
        let make (e: Encoding) (fallback: DecoderFallback) =
            e.DecoderFallback <- fallback
            e.EncoderFallback <- EncoderFallback.ExceptionFallback
            e

        match name.Trim().ToUpperInvariant() with
        | "UTF-8"
        | "UTF8" -> Ok(UTF8Encoding(false, true))
        | "UTF-16"
        | "UTF16"
        | "UTF-16LE" -> Ok(UnicodeEncoding(false, false, true) :> Encoding)
        | "UTF-16BE" -> Ok(UnicodeEncoding(true, false, true) :> Encoding)
        | "US-ASCII"
        | "ASCII" -> Ok(make (Encoding.GetEncoding(20127)) (DecoderFallback.ExceptionFallback))
        | "ISO-8859-1"
        | "ISO8859-1"
        | "LATIN1" -> Ok(make (Encoding.GetEncoding(28591)) (DecoderFallback.ExceptionFallback))
        | other -> Error other

    let private parseIndex (text: string) =
        match Int32.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture) with
        | true, n when n >= 0 -> Some n
        | _ -> None

    let private normalizeLocation (location: string) =
        let t = location.Trim().Replace('\\', '/')
        let parts = t.Split('/') |> Array.filter (fun p -> p <> "" && p <> ".")
        String.Join("/", parts)

    let private validateLocation (kind: string) (rowTypeLocal: string) (rawLocation: string) =
        let t = rawLocation.Trim()

        if t = "" then
            Error(sprintf "meta.xml: the %s table '%s' has an empty data file location." kind rowTypeLocal)
        elif Text.isRemoteLocation t then
            Error(
                sprintf
                    "meta.xml: %s data file '%s' is a web address. Remote data files are not supported."
                    rowTypeLocal
                    t
            )
        else
            let normalized = normalizeLocation t

            if normalized = "" || t.StartsWith("/") || t.StartsWith("\\") then
                Error(sprintf "meta.xml: %s data file '%s' must be a relative path inside the archive." rowTypeLocal t)
            elif normalized.Split('/') |> Array.exists (fun p -> p = "..") then
                Error(sprintf "meta.xml: %s data file '%s' must stay inside the archive." rowTypeLocal t)
            elif
                normalized.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)
                || normalized.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                || normalized.EndsWith(".bz2", StringComparison.OrdinalIgnoreCase)
                || normalized.EndsWith(".xz", StringComparison.OrdinalIgnoreCase)
            then
                Error(
                    sprintf
                        "meta.xml: %s data file '%s' is compressed again. Compressed data files are not supported."
                        rowTypeLocal
                        t
                )
            else
                Ok normalized

    let private parseTable (zip: ZipArchive) (kind: string) (el: XElement) : Result<TableSpec, string> =
        let rowType =
            match attrLocal el "rowType" with
            | Some v when not (String.IsNullOrWhiteSpace v) -> v.Trim()
            | _ -> ""

        if rowType = "" then
            Error(sprintf "meta.xml: the %s table has no rowType." kind)
        else
            let rowTypeLocal = Text.lastUriPart rowType

            if rowTypeLocal = "" then
                Error(sprintf "meta.xml: the %s table has an invalid rowType '%s'." kind rowType)
            elif kind = "core" && rowTypeLocal = "Occurrence" then
                Error
                    "This archive has an Occurrence core. Occurrence cores are not supported yet. Only taxon-core archives are supported."
            elif kind = "core" && rowTypeLocal <> "Taxon" then
                Error(
                    sprintf "The core row type '%s' is not supported. Only taxon cores (Taxon) are supported." rowType
                )
            else
                let filesEl = el.Elements() |> Seq.tryFind (fun e -> localName e = "files")

                let locations =
                    match filesEl with
                    | Some f ->
                        f.Elements()
                        |> Seq.filter (fun e -> localName e = "location")
                        |> Seq.map (fun e -> e.Value)
                        |> Seq.toList
                    | None -> []

                match locations with
                | [] -> Error(sprintf "meta.xml: the %s table '%s' has no data file location." kind rowTypeLocal)
                | _ :: _ :: _ ->
                    Error(
                        sprintf
                            "meta.xml: the %s table '%s' has %d data files. Only one data file per table is supported."
                            kind
                            rowTypeLocal
                            locations.Length
                    )
                | [ rawLocation ] ->
                    match validateLocation kind rowTypeLocal rawLocation with
                    | Error e -> Error e
                    | Ok location ->
                        let entry = zip.GetEntry(location)

                        if isNull entry then
                            Error(
                                sprintf
                                    "meta.xml: %s data file '%s' was not found in the archive."
                                    rowTypeLocal
                                    location
                            )
                        else
                            let encodingName =
                                attrLocal el "encoding"
                                |> Option.map Text.trim
                                |> Option.filter (fun s -> s <> "")
                                |> Option.defaultValue "UTF-8"

                            match strictEncoding encodingName with
                            | Error name -> Error(sprintf "%s: encoding '%s' is not supported." location name)
                            | Ok encoding ->
                                let delimiterRaw = attrLocal el "fieldsTerminatedBy" |> Option.defaultValue ","
                                let delimiterText = unescapeSetting delimiterRaw

                                if delimiterText.Length <> 1 || delimiterText[0] = '\n' || delimiterText[0] = '\r' then
                                    Error(
                                        sprintf
                                            "%s: fieldsTerminatedBy must be one character, got '%s'."
                                            location
                                            delimiterRaw
                                    )
                                else
                                    let delimiter = delimiterText[0]

                                    let quoteResult =
                                        match attrLocal el "fieldsEnclosedBy" with
                                        | None -> Ok(Some '"')
                                        | Some raw ->
                                            let q = unescapeSetting raw

                                            if q = "" then
                                                Ok None
                                            elif q.Length = 1 then
                                                Ok(Some q[0])
                                            else
                                                Error(
                                                    sprintf
                                                        "%s: fieldsEnclosedBy must be empty or one character, got '%s'."
                                                        location
                                                        raw
                                                )

                                    match quoteResult with
                                    | Error e -> Error e
                                    | Ok quote ->
                                        let lineRaw = attrLocal el "linesTerminatedBy" |> Option.defaultValue "\\n"
                                        let lineText = unescapeSetting lineRaw

                                        if lineText <> "\n" && lineText <> "\r\n" && lineText <> "\r" then
                                            Error(
                                                sprintf
                                                    "%s: linesTerminatedBy value '%s' is not supported. Use \\n or \\r\\n."
                                                    location
                                                    lineRaw
                                            )
                                        else
                                            let headerRaw = attrLocal el "ignoreHeaderLines" |> Option.defaultValue "0"

                                            match
                                                Int32.TryParse(
                                                    headerRaw.Trim(),
                                                    NumberStyles.None,
                                                    CultureInfo.InvariantCulture
                                                )
                                            with
                                            | false, _ ->
                                                Error(
                                                    sprintf
                                                        "%s: ignoreHeaderLines must be a whole number, got '%s'."
                                                        location
                                                        headerRaw
                                                )
                                            | true, ignoreHeaderLines ->
                                                let keyElementName = if kind = "core" then "id" else "coreid"

                                                let keyEl =
                                                    el.Elements() |> Seq.tryFind (fun e -> localName e = keyElementName)

                                                let keyIndexResult =
                                                    match keyEl with
                                                    | None ->
                                                        Error(
                                                            sprintf
                                                                "%s: the %s table has no %s column mapping."
                                                                location
                                                                kind
                                                                keyElementName
                                                        )
                                                    | Some k ->
                                                        match attrLocal k "index" |> Option.bind parseIndex with
                                                        | Some idx -> Ok idx
                                                        | None ->
                                                            Error(
                                                                sprintf
                                                                    "%s: the %s column mapping has no valid index."
                                                                    location
                                                                    keyElementName
                                                            )

                                                match keyIndexResult with
                                                | Error e -> Error e
                                                | Ok keyIndex ->
                                                    let mutable fieldError: string option = None
                                                    let fields = ResizeArray<FieldSpec>()

                                                    for fieldEl in
                                                        el.Elements() |> Seq.filter (fun e -> localName e = "field") do
                                                        if fieldError.IsNone then
                                                            let term =
                                                                attrLocal fieldEl "term"
                                                                |> Option.map Text.trim
                                                                |> Option.defaultValue ""

                                                            let termLocal = Text.lastUriPart term

                                                            if termLocal = "" then
                                                                fieldError <-
                                                                    Some(sprintf "%s: a field has no term." location)
                                                            else
                                                                let indexResult =
                                                                    match attrLocal fieldEl "index" with
                                                                    | None -> Ok None
                                                                    | Some raw ->
                                                                        match parseIndex raw with
                                                                        | Some idx -> Ok(Some idx)
                                                                        | None ->
                                                                            Error(
                                                                                sprintf
                                                                                    "%s: field '%s' has an invalid index '%s'."
                                                                                    location
                                                                                    termLocal
                                                                                    raw
                                                                            )

                                                                match indexResult with
                                                                | Error e -> fieldError <- Some e
                                                                | Ok index ->
                                                                    let defaultValue =
                                                                        attrLocal fieldEl "default"
                                                                        |> Option.map Text.trim
                                                                        |> Option.filter (fun s -> s <> "")

                                                                    fields.Add
                                                                        {
                                                                            Index = index
                                                                            Default = defaultValue
                                                                            TermLocal = termLocal
                                                                            Label = Text.humanizeTerm termLocal
                                                                        }

                                                    match fieldError with
                                                    | Some e -> Error e
                                                    | None ->
                                                        let fieldList = fields |> Seq.toList

                                                        if
                                                            kind = "core"
                                                            && not (
                                                                fieldList
                                                                |> List.exists (fun f ->
                                                                    f.TermLocal = "scientificName"
                                                                    && (f.Index.IsSome || f.Default.IsSome))
                                                            )
                                                        then
                                                            Error(
                                                                sprintf
                                                                    "%s: the core table has no scientificName field mapping."
                                                                    location
                                                            )
                                                        else
                                                            let maxIndex =
                                                                let indexes =
                                                                    keyIndex
                                                                    :: (fieldList |> List.choose (fun f -> f.Index))

                                                                List.max indexes

                                                            Ok
                                                                {
                                                                    Settings =
                                                                        {
                                                                            EncodingName = encodingName
                                                                            Encoding = encoding
                                                                            Delimiter = delimiter
                                                                            Quote = quote
                                                                            IgnoreHeaderLines = ignoreHeaderLines
                                                                        }
                                                                    Location = location
                                                                    RowTypeLocal = rowTypeLocal
                                                                    KeyIndex = keyIndex
                                                                    Fields = fieldList
                                                                    MaxIndex = maxIndex
                                                                }

    /// Parse meta.xml from an open archive.
    let parse (zip: ZipArchive) : Result<ArchiveSpec, string> =
        let metaEntry = zip.GetEntry("meta.xml")

        if isNull metaEntry then
            Error "The archive has no meta.xml file at its root."
        else
            let documentResult =
                try
                    use stream = metaEntry.Open()
                    let settings = XmlReaderSettings()
                    settings.DtdProcessing <- DtdProcessing.Prohibit
                    settings.XmlResolver <- null
                    settings.IgnoreComments <- true
                    settings.IgnoreWhitespace <- true
                    use reader = XmlReader.Create(stream, settings)
                    Ok(XDocument.Load(reader))
                with
                | :? XmlException as ex ->
                    Error(
                        sprintf
                            "meta.xml is not valid XML (line %d): %s"
                            ex.LineNumber
                            (Text.collapseWhitespace ex.Message)
                    )
                | ex -> Error(sprintf "meta.xml could not be read: %s" (Text.collapseWhitespace ex.Message))

            match documentResult with
            | Error e -> Error e
            | Ok doc ->
                let root = doc.Root

                if isNull root || root.Name.LocalName <> "archive" then
                    Error "meta.xml does not have an archive root element."
                else
                    let coreElements =
                        root.Elements() |> Seq.filter (fun e -> localName e = "core") |> Seq.toList

                    match coreElements with
                    | [] -> Error "meta.xml has no core table."
                    | _ :: _ :: _ -> Error "meta.xml has more than one core table."
                    | [ coreEl ] ->
                        match parseTable zip "core" coreEl with
                        | Error e -> Error e
                        | Ok core ->
                            let extensionElements =
                                root.Elements() |> Seq.filter (fun e -> localName e = "extension") |> Seq.toList

                            let rec parseExtensions (remaining: XElement list) (acc: TableSpec list) =
                                match remaining with
                                | [] -> Ok(List.rev acc)
                                | el :: rest ->
                                    match parseTable zip "extension" el with
                                    | Error e -> Error e
                                    | Ok spec -> parseExtensions rest (spec :: acc)

                            match parseExtensions extensionElements [] with
                            | Error e -> Error e
                            | Ok extensions ->
                                let metadataLocation =
                                    attrLocal root "metadata"
                                    |> Option.map Text.trim
                                    |> Option.filter (fun s -> s <> "")

                                Ok
                                    {
                                        Core = core
                                        Extensions = extensions
                                        MetadataLocation = metadataLocation
                                    }

    /// The page section for an extension row type.
    let sectionHeading (rowTypeLocal: string) =
        match rowTypeLocal with
        | "Description" -> "Description"
        | "Distribution" -> "Distribution"
        | "VernacularName" -> "Common names"
        | "Reference" -> "References"
        | "Multimedia" -> "Media links"
        | other -> other
