module Tests

open System
open System.Net.Http
open System.Threading.Tasks
open Xunit
open FsUnit.Xunit
open KassettenWechsler.Shared
open KassettenWechsler.DataRetriever
open KassettenWechsler.DataRetriever.Ids

[<Fact>]
let ``initRequiredCanonicalIdSources`` () =
    let artistShortNames = [ "ddf"; "ddfk"; "tkkg"; "pw" ]
    let artistToSourceMap =
        [|
            "ddf", "dmd"
            "ddfk", "dmd"
            "tkkg", "tkkg_website"
        |] |> Map.ofArray
    let canonicalIdSourceGenerators =
        [|
            "dmd", Task.FromResult(Ok (fun _ -> Some (1 |> CanonicalId.create)))
            "tkkg_website", Task.FromResult(Ok (fun _ -> Some (2 |> CanonicalId.create)))
        |] |> Map.ofArray
        
    let result =
        (Program.validateAndInitCanonicalIdSources
            artistShortNames
            artistToSourceMap
            canonicalIdSourceGenerators)
            .GetAwaiter().GetResult()
    
    match result with
    | Ok mappers ->
        mappers.Count |> should equal 3
        mappers["ddf"]("does not matter") |> should equal (Some (CanonicalId 1))
        mappers["ddfk"]("does not matter") |> should equal (Some (CanonicalId 1))
        mappers["tkkg"]("does not matter") |> should equal (Some (CanonicalId 2))
    | Error e ->
        failwith (String.Join(" || ", e))

let private record (number: int) (deezer: string) : Retrievers.Tkkg.TkkgSnapshot.TkkgRecord =
    { Number = number
      Title = $"TKKG Folge %i{number}"
      Description = "Beschreibung"
      LinkfireUrl = None
      SpotifyUrl = None
      AppleMusicUrl = None
      AmazonMusicUrl = None
      DeezerUrl = Some deezer
      YoutubeMusicUrl = None
      LastChecked = None }

let private conflictingRecords = [ record 1 "https://www.deezer.com/album/42"; record 2 "https://www.deezer.com/album/42" ]

[<Fact>]
let ``a conflicting tkkg snapshot fails the startup check and no snapshot passes`` () =
    Program.checkTkkgCanonicalIds None |> Result.isOk |> should equal true
    match Program.checkTkkgCanonicalIds (Some conflictingRecords) with
    | Error [ message ] -> message.Contains("provider id 42") |> should equal true
    | other -> failwith $"unexpected result: %A{other}"

[<Fact>]
let ``a conflicting tkkg snapshot makes the operate step never run`` () =
    let operateCalls = ref 0
    let operate (_: Retrievers.Tkkg.TkkgSnapshot.TkkgRecord list option) =
        operateCalls.Value <- operateCalls.Value + 1
        Task.FromResult<Result<int, string list>>(Ok 1)
    let result =
        Program.loadCheckThenRun (fun () -> Task.FromResult<Result<_, string list>>(Ok (Some conflictingRecords))) operate
        |> fun t -> t.GetAwaiter().GetResult()
    operateCalls.Value |> should equal 0
    match result with
    | Error [ message ] -> message.Contains("provider id 42") |> should equal true
    | other -> failwith $"unexpected result: %A{other}"

[<Fact>]
let ``a valid or absent tkkg snapshot runs the operate step exactly once with that snapshot`` () =
    let runWith (snapshot: Retrievers.Tkkg.TkkgSnapshot.TkkgRecord list option) =
        let operateCalls = ref 0
        let seen = ref None
        let operate (records: Retrievers.Tkkg.TkkgSnapshot.TkkgRecord list option) =
            operateCalls.Value <- operateCalls.Value + 1
            seen.Value <- Some records
            Task.FromResult<Result<int, string list>>(Ok 1)
        let result =
            Program.loadCheckThenRun (fun () -> Task.FromResult<Result<_, string list>>(Ok snapshot)) operate
            |> fun t -> t.GetAwaiter().GetResult()
        match result with
        | Ok 1 -> ()
        | other -> failwith $"unexpected result: %A{other}"
        operateCalls.Value |> should equal 1
        seen.Value |> should equal (Some snapshot)
    runWith None
    runWith (Some [ record 1 "https://www.deezer.com/album/42" ])

let private inputSource (providerId: string) (contentId: string) : Inputs.Source =
    { ProviderId = providerId; ContentId = contentId; Type = "album"; IgnoreIds = []; ItemNameFilter = [] }

let private inputContent (shortName: string) (sources: Inputs.Source list) : Inputs.Content =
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

type private CountingHandler() =
    inherit HttpMessageHandler()
    member val Calls = 0 with get, set
    override this.SendAsync(_request: HttpRequestMessage, _cancellationToken: Threading.CancellationToken) =
        this.Calls <- this.Calls + 1
        Task.FromResult(new HttpResponseMessage(Net.HttpStatusCode.OK))

[<Fact>]
let ``a run without tkkg content returns no snapshot, never reads the environment and makes no http call`` () =
    let lookups = ref 0
    let lookup (_: string) : string option =
        lookups.Value <- lookups.Value + 1
        None
    let config : Inputs.Config =
        { Providers = []
          Content = [ inputContent "ddf" [ inputSource "spotify" "not-tkkg" ] ] }
    let handler = new CountingHandler()
    use client = new HttpClient(handler)
    let result = Program.loadTkkgRecordsWith lookup client config |> fun t -> t.GetAwaiter().GetResult()
    match result with
    | Ok None -> ()
    | other -> failwith $"unexpected result: %A{other}"
    lookups.Value |> should equal 0
    handler.Calls |> should equal 0

[<Fact>]
let ``a run with tkkg content and no github settings fails before any http call`` () =
    let lookups = ref 0
    let lookup (_: string) : string option =
        lookups.Value <- lookups.Value + 1
        None
    let config : Inputs.Config =
        { Providers = []
          Content = [ inputContent Constants.TkkgShortname [ inputSource "amazon" Constants.TkkgSpotifyId ] ] }
    let handler = new CountingHandler()
    use client = new HttpClient(handler)
    let result = Program.loadTkkgRecordsWith lookup client config |> fun t -> t.GetAwaiter().GetResult()
    match result with
    | Error errors ->
        String.Join("\n", errors).Contains("missing: LINKFIRE_DATA_RETRIEVAL") |> should equal true
    | other -> failwith $"unexpected result: %A{other}"
    (lookups.Value > 0) |> should equal true
    handler.Calls |> should equal 0
