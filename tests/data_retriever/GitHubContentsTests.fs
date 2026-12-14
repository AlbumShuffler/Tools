module GitHubContentsTests

open System
open System.Net
open System.Net.Http
open System.Text
open System.Threading
open System.Threading.Tasks
open Xunit
open FsUnit.Xunit
open KassettenWechsler.DataRetriever.Retrievers.Tkkg

type private Captured = {
    Method: string
    Url: string
    Authorization: string
    HasBody: bool
}

type private FakeHandler(respond: unit -> Task<HttpResponseMessage>) =
    inherit HttpMessageHandler()
    member val Captured : Captured option = None with get, set
    member val Calls = 0 with get, set
    override this.SendAsync(request: HttpRequestMessage, _cancellationToken: CancellationToken) =
        this.Calls <- this.Calls + 1
        this.Captured <-
            Some { Method = request.Method.Method
                   Url = request.RequestUri.AbsoluteUri
                   Authorization = (if isNull request.Headers.Authorization then "" else request.Headers.Authorization.ToString())
                   HasBody = not (isNull request.Content) }
        respond ()

let private reply (status: HttpStatusCode) (body: string) : Task<HttpResponseMessage> =
    let message = new HttpResponseMessage(status)
    message.Content <- new StringContent(body)
    Task.FromResult message

let private contentsBody (encoding: string) (content: string) =
    "{\"type\":\"file\",\"encoding\":\"" + encoding + "\",\"content\":\"" + content + "\"}"

let private base64Of (text: string) = Convert.ToBase64String(Encoding.UTF8.GetBytes text)

let private config : SnapshotConfig.GitHubSource =
    { Token = SnapshotConfig.SecretToken "ghp_secret_token"
      Repo = "owner/lnkto"
      Path = "data/records.json"
      Ref = "main" }

let private okOf (result: Result<'a, 'e>) : 'a =
    match result with
    | Ok value -> value
    | Error e -> failwith $"%A{e}"

let private errorOf (result: Result<'a, 'e>) : 'e =
    match result with
    | Error e -> e
    | Ok _ -> failwith "expected an error"

let private fetch (respond: unit -> Task<HttpResponseMessage>) (cfg: SnapshotConfig.GitHubSource) =
    let handler = new FakeHandler(respond)
    let client = new HttpClient(handler)
    let result = GitHubContents.fetchRecordsFile client cfg |> fun t -> t.GetAwaiter().GetResult()
    handler, client, result

[<Fact>]
let ``one get request with the token on the request and not on the client`` () =
    let handler, client, result = fetch (fun () -> reply HttpStatusCode.OK (contentsBody "base64" (base64Of "[]"))) config
    okOf result |> should equal "[]"
    handler.Calls |> should equal 1
    let captured = handler.Captured.Value
    captured.Method |> should equal "GET"
    captured.HasBody |> should equal false
    captured.Url |> should equal "https://api.github.com/repos/owner/lnkto/contents/data/records.json?ref=main"
    captured.Authorization |> should equal "Bearer ghp_secret_token"
    isNull client.DefaultRequestHeaders.Authorization |> should equal true

[<Fact>]
let ``path segments and ref are escaped`` () =
    let cfg = { config with Path = "data/my records.json"; Ref = "feature/x" }
    let handler, _, _ = fetch (fun () -> reply HttpStatusCode.OK (contentsBody "base64" (base64Of "[]"))) cfg
    handler.Captured.Value.Url |> should equal "https://api.github.com/repos/owner/lnkto/contents/data/my%20records.json?ref=feature%2Fx"

[<Fact>]
let ``404 names the path, ref and repo`` () =
    let _, _, result = fetch (fun () -> reply HttpStatusCode.NotFound "") config
    errorOf result |> should equal "records file 'data/records.json' not found on ref 'main' in repo 'owner/lnkto' (404): the file does not exist, or the token has no read access to the repository"

[<Fact>]
let ``401 and 403 are mapped without the token`` () =
    let _, _, unauthorized = fetch (fun () -> reply HttpStatusCode.Unauthorized "") config
    errorOf unauthorized |> should equal "GitHub rejected the token (401): it is expired or revoked"
    let _, _, forbidden = fetch (fun () -> reply HttpStatusCode.Forbidden "") config
    errorOf forbidden |> should equal "GitHub refused the request (403): token lacks read access to the repository, or rate limit reached"

[<Fact>]
let ``other status codes are reported by number`` () =
    let _, _, result = fetch (fun () -> reply HttpStatusCode.InternalServerError "") config
    errorOf result |> should equal "GitHub returned HTTP 500"

[<Fact>]
let ``encoding none is rejected`` () =
    let _, _, result = fetch (fun () -> reply HttpStatusCode.OK (contentsBody "none" "")) config
    errorOf result |> should equal "records file is not base64 (encoding: none); files over 1 MB are not supported by the Contents API"

[<Fact>]
let ``base64 with line breaks is decoded`` () =
    let text = "[{\"number\": 241, \"title\": \"TKKG Folge 241\"}]"
    let encoded = base64Of text
    let withBreaks = encoded.Substring(0, 8) + "\\n" + encoded.Substring(8, 6) + "\\r\\n" + encoded.Substring(14)
    let _, _, result = fetch (fun () -> reply HttpStatusCode.OK (contentsBody "base64" withBreaks)) config
    okOf result |> should equal text

[<Fact>]
let ``invalid base64 is rejected`` () =
    let _, _, result = fetch (fun () -> reply HttpStatusCode.OK (contentsBody "base64" "!!!not-base64!!!")) config
    errorOf result |> should equal "records file is not valid base64"

[<Fact>]
let ``invalid utf-8 is rejected`` () =
    let encoded = Convert.ToBase64String([| 0xFFuy; 0xFEuy |])
    let _, _, result = fetch (fun () -> reply HttpStatusCode.OK (contentsBody "base64" encoded)) config
    errorOf result |> should equal "records file is not valid UTF-8"

[<Fact>]
let ``a response that is not the contents shape is unexpected`` () =
    let _, _, notJson = fetch (fun () -> reply HttpStatusCode.OK "<html>") config
    errorOf notJson |> should equal "GitHub returned an unexpected response for the records file"
    let _, _, missingContent = fetch (fun () -> reply HttpStatusCode.OK "{\"type\":\"file\",\"encoding\":\"base64\"}") config
    errorOf missingContent |> should equal "GitHub returned an unexpected response for the records file"
    let _, _, notAFile = fetch (fun () -> reply HttpStatusCode.OK "{\"type\":\"dir\",\"encoding\":\"base64\",\"content\":\"\"}") config
    errorOf notAFile |> should equal "GitHub returned an unexpected response for the records file"

[<Fact>]
let ``a cancelled request is reported by exception type name only`` () =
    let cancelled () : Task<HttpResponseMessage> = Task.FromCanceled<HttpResponseMessage>(CancellationToken(true))
    let handler, _, result = fetch cancelled config
    errorOf result |> should equal "GitHub request failed: TaskCanceledException"
    handler.Calls |> should equal 1

[<Fact>]
let ``a transport failure is reported by exception type name only`` () =
    let failing () : Task<HttpResponseMessage> = Task.FromException<HttpResponseMessage>(HttpRequestException("connection reset ghp_secret_token"))
    let handler, _, result = fetch failing config
    errorOf result |> should equal "GitHub request failed: HttpRequestException"
    handler.Calls |> should equal 1

[<Fact>]
let ``a server error is not retried`` () =
    let handler, _, result = fetch (fun () -> reply HttpStatusCode.InternalServerError "boom") config
    errorOf result |> should equal "GitHub returned HTTP 500"
    handler.Calls |> should equal 1
