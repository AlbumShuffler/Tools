module AlbumShuffler.DataRetriever.Retrievers.Linkfire

open System
open System.Threading.Tasks
open Microsoft.Playwright

let private serviceLocator =
    "span[data-test='music-service-item-button-label']"

let private imageLocator =
    "xpath=./ancestor::div[contains(@class,'music-service-list__content')][1]//img"

let getLinks (browser: IBrowser) (url: string) =
    task {
        try
            use! context = browser.NewContextAsync()
            use! page = context.NewPageAsync()

            let! _ = page.GotoAsync(url)

            let services = page.Locator(serviceLocator)

            // Wait until Linkfire has rendered at least one service.
            do! services.First.WaitForAsync()

            let! count = services.CountAsync()

            let! links =
                [0 .. count - 1]
                |> List.map (fun i ->
                    task {
                        let! longDesc =
                            services
                                .Nth(i)
                                .Locator(imageLocator)
                                .GetAttributeAsync("longdesc")

                        return longDesc
                    })
                |> Task.WhenAll

            return
                links
                |> Array.choose (fun s ->
                    if System.String.IsNullOrWhiteSpace s then
                        None
                    else
                        Some s)
                |> Array.toList
        with
        | exn ->
            let wrapped = Exception($"Trying to download from '%s{url}' but failed", exn)
            return raise wrapped
    }