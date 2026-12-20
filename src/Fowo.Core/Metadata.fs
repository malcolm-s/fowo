namespace Fowo.Core

open System
open System.IO.Compression
open System.Xml
open System.Xml.Linq

type DatasetMetadata =
    {
        Title: string option
        Creators: string option
        PublicationDate: string option
        Rights: string option
    }

type MetadataRead =
    {
        Metadata: DatasetMetadata
        Warnings: string list
    }

/// Reads dataset metadata from the EML file in an archive. Metadata is optional.
module Metadata =

    let empty =
        {
            Title = None
            Creators = None
            PublicationDate = None
            Rights = None
        }

    let private elementText (el: XElement) =
        let sb = System.Text.StringBuilder()

        let appendPiece (piece: string) =
            let part = piece.Trim()

            if part <> "" then
                if sb.Length > 0 then
                    let last = sb[sb.Length - 1]
                    let first = part[0]
                    let noSpaceBefore = ".,;:)]}!?%".IndexOf(first) >= 0
                    let noSpaceAfter = "([{".IndexOf(last) >= 0

                    if not noSpaceBefore && not noSpaceAfter && not (Char.IsWhiteSpace last) then
                        sb.Append(' ') |> ignore

                sb.Append(part) |> ignore

        for node in el.DescendantNodes() do
            match node with
            | :? XText as t -> appendPiece t.Value
            | _ -> ()

        Text.collapseWhitespace (sb.ToString())

    let private nonEmptyText (el: XElement) =
        let t = elementText el
        if t = "" then None else Some t

    let private childText (parent: XElement) (localName: string) =
        parent.Elements()
        |> Seq.filter (fun e -> e.Name.LocalName = localName)
        |> Seq.tryPick nonEmptyText

    let private descendantText (parent: XElement) (localName: string) =
        parent.Descendants()
        |> Seq.filter (fun e -> e.Name.LocalName = localName)
        |> Seq.tryPick nonEmptyText

    let private creatorText (creator: XElement) =
        let fromName (localName: string) =
            creator.Descendants()
            |> Seq.filter (fun e -> e.Name.LocalName = localName)
            |> Seq.tryPick nonEmptyText

        let individual = fromName "individualName"
        let organization = fromName "organizationName"

        match individual, organization with
        | Some person, Some org when person <> org -> Some(sprintf "%s (%s)" person org)
        | Some person, _ -> Some person
        | None, Some org -> Some org
        | None, None -> nonEmptyText creator

    let private parseMetadata (doc: XDocument) =
        let root = doc.Root

        let dataset =
            doc.Descendants()
            |> Seq.tryFind (fun e -> e.Name.LocalName = "dataset")
            |> Option.defaultValue root

        let childOrDescendant name =
            childText dataset name
            |> Option.orElseWith (fun () -> descendantText dataset name)

        let title = childOrDescendant "title"

        let creators =
            dataset.Elements()
            |> Seq.filter (fun e -> e.Name.LocalName = "creator")
            |> Seq.choose creatorText
            |> Seq.toList

        let creatorsText =
            if creators.IsEmpty then
                None
            else
                Some(String.concat "; " creators)

        let publicationDate = childOrDescendant "pubDate"

        let rights =
            childOrDescendant "intellectualRights"
            |> Option.orElseWith (fun () -> descendantText dataset "license")

        {
            Title = title
            Creators = creatorsText
            PublicationDate = publicationDate
            Rights = rights
        }

    /// Read metadata from the archive. A missing or unreadable file gives a warning.
    let read (zip: ZipArchive) (spec: ArchiveSpec) : MetadataRead =
        let requestedName = spec.MetadataLocation |> Option.defaultValue "eml.xml"

        if Text.isRemoteLocation requestedName then
            {
                Metadata = empty
                Warnings =
                    [
                        sprintf
                            "Metadata file '%s' is a web address and was not fetched; using the archive file name as the title."
                            requestedName
                    ]
            }
        else
            let normalized = requestedName.Trim().Replace('\\', '/').TrimStart('/')
            let entry = if normalized = "" then null else zip.GetEntry(normalized)

            if isNull entry then
                {
                    Metadata = empty
                    Warnings =
                        [
                            sprintf
                                "Metadata file '%s' was not found in the archive; using the archive file name as the title."
                                requestedName
                        ]
                }
            else
                let parseResult =
                    try
                        use stream = entry.Open()
                        let settings = XmlReaderSettings()
                        settings.DtdProcessing <- DtdProcessing.Prohibit
                        settings.XmlResolver <- null
                        settings.IgnoreComments <- true
                        settings.IgnoreWhitespace <- true
                        use reader = XmlReader.Create(stream, settings)
                        let doc = XDocument.Load(reader)
                        Ok(parseMetadata doc)
                    with ex ->
                        Error ex.Message

                match parseResult with
                | Error _ ->
                    {
                        Metadata = empty
                        Warnings =
                            [
                                sprintf
                                    "Metadata file '%s' could not be read; using the archive file name as the title."
                                    requestedName
                            ]
                    }
                | Ok metadata ->
                    if metadata.Title.IsNone then
                        {
                            Metadata = metadata
                            Warnings =
                                [
                                    sprintf
                                        "Metadata file '%s' has no title; using the archive file name as the title."
                                        requestedName
                                ]
                        }
                    else
                        { Metadata = metadata; Warnings = [] }
