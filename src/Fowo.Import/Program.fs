module Fowo.Import.Cli

open System
open System.IO
open Fowo.Core

let usage =
    """fowo import - import a Darwin Core Archive into a SQLite database

Usage:
  fowo import <archive.zip> [--database <path>]
  fowo --help

Options:
  --database <path>   SQLite database path (default: data/plants.db)
  --help              Show this help"""

let private defaultDatabase = "data/plants.db"

type private ParsedCommand =
    | ShowHelp
    | RunImport of archive: string * database: string
    | UsageError of string

let private parseArgs (args: string list) =
    match args with
    | [] -> UsageError "No command was given."
    | [ "--help" ]
    | [ "-h" ]
    | [ "help" ] -> ShowHelp
    | "import" :: rest ->
        let rec loop (remaining: string list) (archive: string option) (database: string option) =
            match remaining with
            | [] ->
                match archive with
                | Some path -> RunImport(path, database |> Option.defaultValue defaultDatabase)
                | None -> UsageError "The import command needs an archive path."
            | ("--help" | "-h") :: _ -> ShowHelp
            | "--database" :: value :: tail ->
                if database.IsSome then
                    UsageError "The --database option was given twice."
                else
                    loop tail archive (Some value)
            | [ "--database" ] -> UsageError "The --database option needs a path."
            | arg :: tail when arg.StartsWith("--database=", StringComparison.Ordinal) ->
                let value = arg.Substring("--database=".Length)

                if value = "" then
                    UsageError "The --database option needs a path."
                elif database.IsSome then
                    UsageError "The --database option was given twice."
                else
                    loop tail archive (Some value)
            | arg :: _ when arg.StartsWith("-", StringComparison.Ordinal) ->
                UsageError(sprintf "Unknown option '%s'." arg)
            | arg :: tail ->
                match archive with
                | Some _ -> UsageError(sprintf "Unexpected argument '%s'." arg)
                | None -> loop tail (Some arg) database

        loop rest None None
    | command :: _ -> UsageError(sprintf "Unknown command '%s'." command)

let run (args: string array) (out: TextWriter) (err: TextWriter) : int =
    match parseArgs (List.ofArray args) with
    | ShowHelp ->
        out.WriteLine(usage)
        0
    | UsageError message ->
        err.WriteLine(message)
        err.WriteLine()
        err.WriteLine(usage)
        2
    | RunImport(archive, database) ->
        match Importer.runImport archive database with
        | ImportSucceeded summary ->
            out.Write(Importer.formatSummary summary)
            0
        | ImportFailed reason ->
            err.WriteLine("Import failed.")
            err.WriteLine(reason)
            err.WriteLine("No data was changed.")
            1

[<EntryPoint>]
let main args =
    try
        Console.OutputEncoding <- Text.Encoding.UTF8
    with _ ->
        ()

    run args Console.Out Console.Error
