module KassettenWechsler.DataRetriever.Retrievers.Tkkg.GitHubContents

open System
open System.Net
open System.Net.Http
open System.Net.Http.Headers
open System.Text
open System.Text.Json
open System.Threading
open System.Threading.Tasks

let private unexpectedResponse = Error "GitHub returned an unexpected response for the records file"

let private escapePath (path: string) : string =
    path.Split('/') |> Array.map Uri.EscapeDataString |> String.concat "/"

let private buildRequest (config: SnapshotConfig.GitHubSource) : HttpRequestMessage =
    let repo = config.Repo.Split('/') |> Array.map Uri.EscapeDataString |> String.concat "/"
    let url = $"https://api.github.com/repos/%s{repo}/contents/%s{escapePath config.Path}?ref=%s{Uri.EscapeDataString config.Ref}"
    let request = new HttpRequestMessage(HttpMethod.Get, url)
    request.Headers.Authorization <- AuthenticationHeaderValue("Bearer", config.Token.Value)
    request.Headers.Accept.Add(MediaTypeWithQualityHeaderValue("application/vnd.github+json"))
    request.Headers.Add("X-GitHub-Api-Version", "2022-11-28")
    request.Headers.UserAgent.ParseAdd("KassettenWechsler.DataRetriever")
    request

let private statusError (config: SnapshotConfig.GitHubSource) (status: HttpStatusCode) : Result<string, string> =
    match int status with
    | 401 -> Error "GitHub rejected the token (401): it is expired or revoked"
    | 403 -> Error "GitHub refused the request (403): token lacks read access to the repository, or rate limit reached"
    | 404 -> Error $"records file '%s{config.Path}' not found on ref '%s{config.Ref}' in repo '%s{config.Repo}' (404): the file does not exist, or the token has no read access to the repository"
    | code -> Error $"GitHub returned HTTP %i{code}"

let private contentFields (body: string) : Result<string * string, string> =
    try
        use document = JsonDocument.Parse body
        let root = document.RootElement
        let text (name: string) : string option =
            match root.TryGetProperty name with
            | true, value when value.ValueKind = JsonValueKind.String -> Some (value.GetString())
            | _ -> None
        if root.ValueKind <> JsonValueKind.Object then unexpectedResponse
        else
            match text "type", text "encoding", text "content" with
            | Some "file", Some encoding, Some content -> Ok (encoding, content)
            | _ -> unexpectedResponse
    with :? JsonException -> unexpectedResponse

let private decodeContent (encoding: string) (content: string) : Result<string, string> =
    if encoding <> "base64" then
        Error $"records file is not base64 (encoding: %s{encoding}); files over 1 MB are not supported by the Contents API"
    else
        try
            let compact = String(content |> Seq.filter (Char.IsWhiteSpace >> not) |> Array.ofSeq)
            Ok (UTF8Encoding(false, true).GetString(Convert.FromBase64String compact))
        with
        | :? FormatException -> Error "records file is not valid base64"
        | :? DecoderFallbackException -> Error "records file is not valid UTF-8"

let private decodeBody (body: string) : Result<string, string> =
    contentFields body |> Result.bind (fun (encoding, content) -> decodeContent encoding content)

/// <summary>
/// Reads the decoded text of the records file with one GET on the GitHub Contents API.
/// Errors never include the token, the headers or the response body.
/// </summary>
let fetchRecordsFile (client: HttpClient) (config: SnapshotConfig.GitHubSource) : Task<Result<string, string>> =
    task {
        try
            use cancellation = new CancellationTokenSource(TimeSpan.FromSeconds 30.0)
            use request = buildRequest config
            use! response = client.SendAsync(request, cancellation.Token)
            if response.StatusCode = HttpStatusCode.OK then
                let! body = response.Content.ReadAsStringAsync(cancellation.Token)
                return decodeBody body
            else
                return statusError config response.StatusCode
        with ex ->
            return Error $"GitHub request failed: %s{ex.GetType().Name}"
    }
