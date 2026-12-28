module Fowo.Web.App

open System
open System.Globalization
open System.IO
open Microsoft.AspNetCore.Http
open Microsoft.Extensions.DependencyInjection
open Microsoft.Extensions.Logging
open Giraffe
open Giraffe.ViewEngine
open Fowo.Core

let private defaultDatabasePath () =
    Path.Combine(Environment.CurrentDirectory, "data", "plants.db")

let private databaseOverride () =
    match Environment.GetEnvironmentVariable "FOWO_DB" with
    | null -> None
    | value when String.IsNullOrWhiteSpace value -> None
    | value -> Some value

/// FOWO_DB overrides the default database path. Relative paths use the current directory.
let resolveDatabasePath () =
    match databaseOverride () with
    | Some value -> Path.GetFullPath(value)
    | None -> defaultDatabasePath ()

let private setupCommand () =
    match databaseOverride () with
    | None -> Views.defaultImportCommand
    | Some value ->
        let shown =
            if value.Contains(' ') then
                sprintf "\"%s\"" value
            else
                value

        sprintf "%s --database %s" Views.defaultImportCommand shown

let private logBroken (ctx: HttpContext) (detail: string) =
    try
        let factory = ctx.RequestServices.GetRequiredService<ILoggerFactory>()
        let logger = factory.CreateLogger("Fowo.Web")
        logger.LogError("Database error: {Detail}", detail)
    with _ ->
        ()

let private page status (view: XmlNode) : HttpHandler =
    setStatusCode status
    >=> setHttpHeader "Cache-Control" "no-store"
    >=> htmlView view

let homeHandler: HttpHandler =
    fun next ctx ->
        match Read.getHome (resolveDatabasePath ()) with
        | NoData -> page 200 (Views.setupView (setupCommand ())) next ctx
        | Broken detail ->
            logBroken ctx detail
            page 500 (Views.brokenView ()) next ctx
        | Ready dataset -> page 200 (Views.homeView dataset) next ctx

let private queryValue (ctx: HttpContext) (name: string) =
    match ctx.Request.Query.TryGetValue name with
    | true, values -> values.ToString()
    | _ -> ""

let private parsePage (text: string) =
    match Int32.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture) with
    | true, value -> value
    | _ -> 0

let browseHandler: HttpHandler =
    fun next ctx ->
        let query = queryValue ctx "q"
        let pageNumber = parsePage (queryValue ctx "page")

        match Read.getBrowse (resolveDatabasePath ()) query pageNumber with
        | NoData -> page 200 (Views.setupView (setupCommand ())) next ctx
        | Broken detail ->
            logBroken ctx detail
            page 500 (Views.brokenView ()) next ctx
        | Ready data -> page 200 (Views.browseView data.Dataset data.Results) next ctx

let familiesHandler: HttpHandler =
    fun next ctx ->
        match Read.getFamilies (resolveDatabasePath ()) with
        | NoData -> page 200 (Views.setupView (setupCommand ())) next ctx
        | Broken detail ->
            logBroken ctx detail
            page 500 (Views.brokenView ()) next ctx
        | Ready data -> page 200 (Views.familiesView data.Dataset data.Families) next ctx

let private familyHandler (key: string) : HttpHandler =
    fun next ctx ->
        match Read.getFamily (resolveDatabasePath ()) key with
        | NoData -> page 200 (Views.setupView (setupCommand ())) next ctx
        | Broken detail ->
            logBroken ctx detail
            page 500 (Views.brokenView ()) next ctx
        | Ready data ->
            match data.Family with
            | Some family -> page 200 (Views.familyView data.Dataset family) next ctx
            | None -> page 404 (Views.familyNotFoundView data.Dataset) next ctx

let private taxonHandler (key: string) : HttpHandler =
    fun next ctx ->
        match Read.getTaxon (resolveDatabasePath ()) key with
        | NoData -> page 200 (Views.setupView (setupCommand ())) next ctx
        | Broken detail ->
            logBroken ctx detail
            page 500 (Views.brokenView ()) next ctx
        | Ready data ->
            match data.Taxon with
            | Some taxon -> page 200 (Views.taxonView data.Dataset taxon) next ctx
            | None -> page 404 (Views.taxonNotFoundView data.Dataset) next ctx

let cssHandler: HttpHandler =
    fun _ ctx ->
        ctx.Response.ContentType <- "text/css; charset=utf-8"

        task {
            do! ctx.Response.WriteAsync(Views.css)
            return Some ctx
        }

let notFoundHandler: HttpHandler =
    fun next ctx ->
        match Read.getHome (resolveDatabasePath ()) with
        | NoData -> page 404 (Views.pageNotFoundView None) next ctx
        | Broken detail ->
            logBroken ctx detail
            page 500 (Views.brokenView ()) next ctx
        | Ready dataset -> page 404 (Views.pageNotFoundView (Some dataset)) next ctx

let webApp: HttpHandler =
    choose
        [
            GET
            >=> choose
                    [
                        route "/" >=> homeHandler
                        route "/site.css" >=> cssHandler
                        route "/families" >=> familiesHandler
                        routef "/families/%s" familyHandler
                        route "/species" >=> browseHandler
                        routef "/species/%s" taxonHandler
                    ]
            notFoundHandler
        ]
