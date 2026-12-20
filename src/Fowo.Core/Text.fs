namespace Fowo.Core

open System
open System.Globalization
open System.Text

/// Text helpers shared by the importer and the read queries.
module Text =

    let trim (s: string) = if isNull s then "" else s.Trim()

    let trimmedOption (s: string) =
        let t = trim s
        if t = "" then None else Some t

    /// Fold text for search: remove accent marks and lower-case it.
    let fold (s: string) =
        if String.IsNullOrEmpty s then
            ""
        else
            let decomposed = s.Normalize(NormalizationForm.FormD)
            let sb = StringBuilder(decomposed.Length)

            for c in decomposed do
                if CharUnicodeInfo.GetUnicodeCategory c <> UnicodeCategory.NonSpacingMark then
                    sb.Append(Char.ToLowerInvariant c) |> ignore

            sb.ToString().Normalize(NormalizationForm.FormC)

    /// Make a URL-safe, injective key from a page key.
    /// Letters, digits and underscore stay. Every other code point becomes
    /// "-" + lower-case hex code point + "-". A literal hyphen is encoded too.
    let urlKey (pageKey: string) =
        let sb = StringBuilder(pageKey.Length + 8)
        let mutable i = 0

        while i < pageKey.Length do
            let cp = Char.ConvertToUtf32(pageKey, i)

            if cp < 128 && (Char.IsAsciiLetterOrDigit(char cp) || char cp = '_') then
                sb.Append(char cp) |> ignore
            else
                sb.Append('-').Append(cp.ToString("x", CultureInfo.InvariantCulture)).Append('-')
                |> ignore

            i <- i + Char.ConvertFromUtf32(cp).Length

        sb.ToString()

    /// Turn a Darwin Core term local name into readable words.
    /// For example countryCode becomes "Country code" and taxonID becomes "Taxon ID".
    let humanizeTerm (localName: string) =
        if String.IsNullOrWhiteSpace localName then
            ""
        else
            let cleaned = localName.Replace('_', ' ').Replace('-', ' ')
            let words = ResizeArray<string>()

            for rawWord in cleaned.Split([| ' ' |], StringSplitOptions.RemoveEmptyEntries) do
                let mutable start = 0
                let mutable i = 0

                while i < rawWord.Length do
                    if i > 0 then
                        let prev = rawWord[i - 1]
                        let curr = rawWord[i]
                        let nextIsLower = i + 1 < rawWord.Length && Char.IsLower rawWord[i + 1]

                        if
                            Char.IsUpper curr
                            && (Char.IsLower prev || Char.IsDigit prev || (Char.IsUpper prev && nextIsLower))
                        then
                            words.Add(rawWord.Substring(start, i - start))
                            start <- i

                    i <- i + 1

                words.Add(rawWord.Substring(start))

            let formatWord (index: int) (w: string) =
                if w = "" then
                    ""
                elif w.Length > 1 && w |> Seq.forall (fun c -> Char.IsUpper c || Char.IsDigit c) then
                    w
                elif index = 0 then
                    string (Char.ToUpperInvariant w[0]) + w.Substring(1).ToLowerInvariant()
                else
                    w.ToLowerInvariant()

            words
            |> Seq.filter (fun w -> w <> "")
            |> Seq.mapi formatWord
            |> String.concat " "

    /// The last part of a URI, after the last slash or hash.
    let lastUriPart (uri: string) =
        let t = trim uri

        if t = "" then
            ""
        else
            let idx = t.LastIndexOfAny([| '/'; '#' |])
            let part = if idx >= 0 then t.Substring(idx + 1) else t
            part.Trim()

    /// Return the address when it is an absolute http or https URL.
    let safeHttpUrl (value: string) =
        let t = trim value

        if t = "" then
            None
        else
            let mutable uri = null

            if
                Uri.TryCreate(t, UriKind.Absolute, &uri)
                && (uri.Scheme = Uri.UriSchemeHttp || uri.Scheme = Uri.UriSchemeHttps)
                && not (String.IsNullOrWhiteSpace uri.Host)
            then
                Some t
            else
                None

    /// Replace runs of whitespace with a single space.
    let collapseWhitespace (s: string) =
        if isNull s then
            ""
        else
            let sb = StringBuilder(s.Length)
            let mutable lastWasSpace = false

            for c in s do
                if Char.IsWhiteSpace c then
                    if not lastWasSpace then
                        sb.Append(' ') |> ignore

                    lastWasSpace <- true
                else
                    sb.Append(c) |> ignore
                    lastWasSpace <- false

            sb.ToString().Trim()

    /// True when the value looks like a web address rather than a ZIP path.
    let isRemoteLocation (location: string) =
        let t = trim location

        t.Contains("://", StringComparison.Ordinal)
        || t.StartsWith("http:", StringComparison.OrdinalIgnoreCase)
        || t.StartsWith("https:", StringComparison.OrdinalIgnoreCase)
