module SnapshotConfigTests

open System
open Xunit
open FsUnit.Xunit
open KassettenWechsler.Shared
open KassettenWechsler.DataRetriever
open KassettenWechsler.DataRetriever.Retrievers.Tkkg

let private lookupOf (pairs: (string * string) list) (name: string) : string option =
    pairs |> List.tryFind (fun (k, _) -> k = name) |> Option.map snd

let private token = "ghp_super_secret_value"
let private requiredPairs = [ "LINKFIRE_DATA_RETRIEVAL", token; "LINKFIRE_GITHUB_REPO", "owner/lnkto" ]

let private errorsOf (result: Result<SnapshotConfig.GitHubSource, string list>) =
    match result with
    | Error errors -> errors
    | Ok _ -> failwith "expected the load to fail"

let private okOf (result: Result<SnapshotConfig.GitHubSource, string list>) =
    match result with
    | Ok value -> value
    | Error errors -> failwith (String.Join(" | ", errors))

[<Fact>]
let ``defaults for path and ref are data/records.json and main`` () =
    let config = SnapshotConfig.load (lookupOf requiredPairs) |> okOf
    config.Repo |> should equal "owner/lnkto"
    config.Path |> should equal "data/records.json"
    config.Ref |> should equal "main"

[<Fact>]
let ``explicit path and ref are used`` () =
    let pairs = requiredPairs @ [ "LINKFIRE_GITHUB_PATH", "data/other.json"; "LINKFIRE_GITHUB_REF", "feature/x" ]
    let config = SnapshotConfig.load (lookupOf pairs) |> okOf
    config.Path |> should equal "data/other.json"
    config.Ref |> should equal "feature/x"

[<Fact>]
let ``a missing token is reported by name and the message does not contain any value`` () =
    let errors = errorsOf (SnapshotConfig.load (lookupOf [ "LINKFIRE_GITHUB_REPO", "owner/lnkto" ]))
    let text = String.Join("\n", errors)
    text.Contains("LINKFIRE_DATA_RETRIEVAL") |> should equal true
    text.Contains("missing: LINKFIRE_DATA_RETRIEVAL") |> should equal true

[<Fact>]
let ``the old token variable is not read`` () =
    let errors = errorsOf (SnapshotConfig.load (lookupOf [ "LINKFIRE_GITHUB_TOKEN", token; "LINKFIRE_GITHUB_REPO", "owner/lnkto" ]))
    String.Join("\n", errors).Contains("missing: LINKFIRE_DATA_RETRIEVAL") |> should equal true

[<Fact>]
let ``a missing repo is reported by name`` () =
    let errors = errorsOf (SnapshotConfig.load (lookupOf [ "LINKFIRE_DATA_RETRIEVAL", token ]))
    String.Join("\n", errors).Contains("missing: LINKFIRE_GITHUB_REPO") |> should equal true

[<Fact>]
let ``a blank token counts as missing`` () =
    let errors = errorsOf (SnapshotConfig.load (lookupOf [ "LINKFIRE_DATA_RETRIEVAL", "   "; "LINKFIRE_GITHUB_REPO", "owner/lnkto" ]))
    String.Join("\n", errors).Contains("missing: LINKFIRE_DATA_RETRIEVAL") |> should equal true

[<Fact>]
let ``a repo that is not owner slash name is rejected`` () =
    let errors = errorsOf (SnapshotConfig.load (lookupOf [ "LINKFIRE_DATA_RETRIEVAL", token; "LINKFIRE_GITHUB_REPO", "owner" ]))
    errors |> should equal [ "LINKFIRE_GITHUB_REPO must have the form owner/name" ]

[<Theory>]
[<InlineData("owner/..")>]
[<InlineData("../name")>]
[<InlineData("./name")>]
[<InlineData("owner/.")>]
let ``a repo whose owner or name is a dot segment is rejected`` (repo: string) =
    let errors = errorsOf (SnapshotConfig.load (lookupOf [ "LINKFIRE_DATA_RETRIEVAL", token; "LINKFIRE_GITHUB_REPO", repo ]))
    errors |> should equal [ "LINKFIRE_GITHUB_REPO must not contain a '.' or '..' segment" ]

[<Fact>]
let ``a repo whose name only starts with dots is accepted`` () =
    let config = SnapshotConfig.load (lookupOf [ "LINKFIRE_DATA_RETRIEVAL", token; "LINKFIRE_GITHUB_REPO", "owner/..lnkto" ]) |> okOf
    config.Repo |> should equal "owner/..lnkto"

[<Theory>]
[<InlineData("/data/records.json")>]
[<InlineData("data/../records.json")>]
[<InlineData("data//records.json")>]
[<InlineData("data/records json")>]
let ``an invalid path is rejected`` (path: string) =
    let pairs = requiredPairs @ [ "LINKFIRE_GITHUB_PATH", path ]
    let errors = errorsOf (SnapshotConfig.load (lookupOf pairs))
    errors |> should equal [ "LINKFIRE_GITHUB_PATH is not a valid repository path" ]

[<Theory>]
[<InlineData("LINKFIRE_GITHUB_PATH")>]
[<InlineData("LINKFIRE_GITHUB_REF")>]
let ``a set but blank path or ref is an error and does not fall back to the default`` (name: string) =
    let pairs = requiredPairs @ [ name, "   " ]
    errorsOf (SnapshotConfig.load (lookupOf pairs)) |> should equal [ $"{name} is set but blank" ]

[<Fact>]
let ``an unset path or ref uses the default without an error`` () =
    let config = SnapshotConfig.load (lookupOf requiredPairs) |> okOf
    config.Path |> should equal "data/records.json"
    config.Ref |> should equal "main"

[<Fact>]
let ``a ref containing dot dot is rejected`` () =
    let pairs = requiredPairs @ [ "LINKFIRE_GITHUB_REF", "a..b" ]
    errorsOf (SnapshotConfig.load (lookupOf pairs)) |> should equal [ "LINKFIRE_GITHUB_REF is not a valid git ref" ]

[<Fact>]
let ``the token is redacted in ToString`` () =
    (SnapshotConfig.SecretToken token).ToString() |> should equal "<redacted>"
    let config = SnapshotConfig.load (lookupOf requiredPairs) |> okOf
    config.Token.ToString().Contains(token) |> should equal false
    config.Token.Value |> should equal token


let private source (contentId: string) : Inputs.Source =
    { ProviderId = "amazon"; ContentId = contentId; Type = "album"; IgnoreIds = []; ItemNameFilter = [] }

let private content (shortName: string) (sources: Inputs.Source list) : Inputs.Content =
    { ShortName = shortName
      Priority = 1
      Icon = ""
      CoverCenterX = 0
      CoverCenterY = 0
      AltCoverCenterX = None
      AltCoverCenterY = None
      CoverColorA = ""
      CoverColorB = ""
      Sources = sources }

let private configWith (contents: Inputs.Content list) : Inputs.Config =
    { Providers = []; Content = contents }

[<Fact>]
let ``the gate is on for a tkkg shortname`` () =
    SnapshotConfig.needsTkkgSnapshot (configWith [ content Constants.TkkgShortname [ source Constants.DdfSpotifyId ] ]) |> should equal true

[<Fact>]
let ``the gate is on for the tkkg spotify content id under another shortname`` () =
    SnapshotConfig.needsTkkgSnapshot (configWith [ content "other" [ source Constants.TkkgSpotifyId ] ]) |> should equal true

[<Fact>]
let ``the gate is off when the input has no tkkg content`` () =
    SnapshotConfig.needsTkkgSnapshot (configWith [ content Constants.DdfShortname [ source Constants.DdfSpotifyId ] ]) |> should equal false

[<Fact>]
let ``a trailing newline in the token is trimmed before use`` () =
    let config = SnapshotConfig.load (lookupOf [ "LINKFIRE_DATA_RETRIEVAL", token + "\n"; "LINKFIRE_GITHUB_REPO", "owner/lnkto" ]) |> okOf
    config.Token.Value |> should equal token
