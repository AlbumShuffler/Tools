module KassettenWechsler.DataRetriever.Retrievers.Tkkg.SnapshotConfig

open System
open System.Text.RegularExpressions
open KassettenWechsler.Shared
open KassettenWechsler.DataRetriever

[<Sealed>]
type SecretToken(value: string) =
    member _.Value = value
    override _.ToString() = "<redacted>"

type GitHubSource = {
    Token: SecretToken
    Repo: string
    Path: string
    Ref: string
}

let private tokenVariable = "LINKFIRE_DATA_RETRIEVAL"
let private repoVariable = "LINKFIRE_GITHUB_REPO"
let private pathVariable = "LINKFIRE_GITHUB_PATH"
let private refVariable = "LINKFIRE_GITHUB_REF"

let private defaultPath = "data/records.json"
let private defaultRef = "main"

let private repoPattern = Regex(@"\A[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+\z")

let private hasValidChars (value: string) =
    value |> Seq.forall (fun c -> Char.IsAsciiLetterOrDigit c || c = '.' || c = '_' || c = '/' || c = '-')

let private isValidPath (path: string) =
    hasValidChars path &&
    (path.Split('/') |> Array.forall (fun segment -> segment <> "" && segment <> ".."))

let private isValidRef (gitRef: string) =
    hasValidChars gitRef && not (gitRef.Contains(".."))

/// <summary>
/// Reads and validates the GitHub settings for the TKKG records file. Errors name the variables, never their values.
/// </summary>
let load (lookup: string -> string option) : Result<GitHubSource, string list> =
    let valueOf (name: string) = lookup name |> Option.filter (fun v -> not (String.IsNullOrWhiteSpace v))
    let token = valueOf tokenVariable |> Option.map (fun t -> t.Trim())
    let repo = valueOf repoVariable
    let optionalSetting (name: string) (fallback: string) : Result<string, string> =
        match lookup name with
        | None -> Ok fallback
        | Some v when String.IsNullOrWhiteSpace v -> Error $"%s{name} is set but blank"
        | Some v -> Ok v
    let path = optionalSetting pathVariable defaultPath
    let gitRef = optionalSetting refVariable defaultRef

    let missingError =
        match [ tokenVariable, token; repoVariable, repo ] |> List.filter (snd >> Option.isNone) with
        | [] -> None
        | missing ->
            let names = missing |> List.map fst |> String.concat ", "
            Some $"TKKG source needs %s{tokenVariable} and %s{repoVariable} because the input contains TKKG content; missing: %s{names}"

    let repoError =
        match repo with
        | Some r when not (repoPattern.IsMatch r) -> Some $"%s{repoVariable} must have the form owner/name"
        | Some r when r.Split('/') |> Array.exists (fun segment -> segment = "." || segment = "..") ->
            Some $"%s{repoVariable} must not contain a '.' or '..' segment"
        | _ -> None

    let pathError =
        match path with
        | Error blank -> Some blank
        | Ok p when not (isValidPath p) -> Some $"%s{pathVariable} is not a valid repository path"
        | Ok _ -> None
    let refError =
        match gitRef with
        | Error blank -> Some blank
        | Ok r when not (isValidRef r) -> Some $"%s{refVariable} is not a valid git ref"
        | Ok _ -> None

    let errors = [ missingError; repoError; pathError; refError ] |> List.choose id
    match token, repo, path, gitRef, errors with
    | Some t, Some r, Ok p, Ok g, [] -> Ok { Token = SecretToken t; Repo = r; Path = p; Ref = g }
    | _ -> Error errors


/// The process environment as a lookup for <c>load</c>. The only place that reads the TKKG settings.
let environmentLookup (name: string) : string option =
    Environment.GetEnvironmentVariable name |> Option.ofObj


/// <summary>
/// The TKKG snapshot is needed when the input has TKKG content, either as the artist or as the TKKG Spotify source.
/// </summary>
let needsTkkgSnapshot (config: Inputs.Config) : bool =
    config.Content |> List.exists (fun c ->
        c.ShortName = Constants.TkkgShortname ||
        c.Sources |> List.exists (fun s -> s.ContentId = Constants.TkkgSpotifyId))
