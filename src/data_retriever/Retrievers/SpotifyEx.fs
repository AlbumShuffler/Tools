module KassettenWechsler.DataRetriever.Retrievers.SpotifyEx

open System
open System.Collections.Generic
open System.Net.Http
open System.Text
open System.Text.Json.Serialization
open System.Threading.Tasks
open FsToolkit.ErrorHandling
open KassettenWechsler.Shared

type SpotifyConfig = {
    ClientId: string
    ClientSecret: string
}


[<CLIMutable>]
type AccessToken = {
    [<JsonPropertyName("access_token")>]
    Token: string
    [<JsonPropertyName("token_type")>]
    Type: string
    [<JsonPropertyName("expires_in")>]
    ExpiresIn: int
}


type private StreamResult
    = Opened of IO.Stream
    | RateLimited of TimeSpan
    | Failed of string


/// <summary>
/// Performs a rate limit aware request. Takes a request factory (not a request) and launches continuous request until
/// a non-rate-limit error occurs, the request succeeds or the retry limit is exceeded
/// </summary>
/// <remarks>
/// Uses a request factory instead of a request because the latter can only be sent once
/// </remarks>
let performRateLimitAwareRequest<'a> (client: HttpClient) (requestFactory: unit -> HttpRequestMessage) : TaskResult<string, string> =
    let maximumNumberOfRetries = 20
    let defaultRetryDelay = TimeSpan.FromSeconds(5L)
    
    let rec step counter : TaskResult<string, string> =
        task {
            if counter >= maximumNumberOfRetries then
                return Error $"Exceeded retry count limit (%i{maximumNumberOfRetries}) while querying Tidal"
            else
                let! response = client.SendAsync(requestFactory ())
                let shouldRetry = (response.StatusCode |> int) = 429
                if shouldRetry then
                    let retryDelay =
                        if response.Headers.RetryAfter.Delta.HasValue then response.Headers.RetryAfter.Delta.Value
                        else defaultRetryDelay
                    do! Task.Delay(retryDelay)
                    return! step (counter + 1)
                else if response.IsSuccessStatusCode = false then  
                    let! body = 
                        try
                            response.Content.ReadAsStringAsync ()
                        with 
                        | exn -> Task.FromResult($"Error reading response body: %s{exn.Message}")
                    return Error $"Encountered %A{response.StatusCode}: %s{body}" 
                else
                    let! body = response.Content.ReadAsStringAsync ()
                    return body |> Ok
        }
    step 1


let getAccessToken (client: HttpClient) (config: SpotifyConfig) : TaskResult<AccessToken, string> =
    taskResult {
        let url = "https://accounts.spotify.com/api/token"
        use request = new HttpRequestMessage(HttpMethod.Post, url)
        
        let credentials =
            Encoding.ASCII.GetBytes($"{config.ClientId}:{config.ClientSecret}")
            |> Convert.ToBase64String
        do request.Headers.Authorization <- System.Net.Http.Headers.AuthenticationHeaderValue("Basic", credentials)
        
        use requestContent = new FormUrlEncodedContent([| KeyValuePair("grant_type", "client_credentials") |])
        do request.Content <- requestContent
            
        let! response = client.SendAsync(request)
            
        let! content = response.Content.ReadAsStringAsync()
        if response.IsSuccessStatusCode then
            try
                return Json.deserialize<AccessToken>(content)
            with
            | exn -> return! Error $"Could not parse Spotify access token because: %s{exn.Message}"
        else
            return! Error $"Spotify authentication response has status code %A{response.StatusCode} and says: %s{content}"
    }




let retriever (client: HttpClient) (config: SpotifyConfig) (s: Inputs.Source) : TaskResult<Intermediate.Artist * Outputs.Audiobook list, string> =
    taskResult {
        return failwith "rekt"
    }