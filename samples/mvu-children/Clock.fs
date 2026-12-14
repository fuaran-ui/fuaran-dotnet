/// The clock child (Phase 3178): a repeating timer listed as a RESOURCE, so the runtime starts it while the child is
/// live and stops it when the shell stops listing the child's resources (the address moved to another child). Its
/// body is reached only through the dynamic import in `Shell.fs`.
module MvuChildren.Clock

open System
open Fable.Core
open Fuaran.MVU
open Fuaran.MVU.Browser
open Fuaran.UI
open Fuaran.UI.Types
open Fuaran.UI.MVU

type Msg = | Tick

/// The timer resource's key inside the child; the shell's composition prefixes it with the child's id.
let private timerKey = ResourceKey.constant "tick"

/// How many of this child's timers are running. A development build prints it on every change, and writes it to
/// the document element's `data-live-timers`, so leaving the clock can be seen to stop its timer.
let mutable private liveTimers = 0

#if DEBUG
[<Emit("document.documentElement.setAttribute('data-live-timers', $0)")>]
let private showLiveTimers (count: string) : unit = jsNative
#endif

let private report () =
#if DEBUG
    JS.console.info (sprintf "[mvu-children] live timers: %d" liveTimers)
    showLiveTimers (string liveTimers)
#else
    ()
#endif

/// The repeating timer, started by the browser's own performer and counted while it runs.
let private startTimer (key: ResourceKey) (resource: StandardResource) : Started<Msg> =
    // The only resource this child lists is the repeating timer, whose only answer is `Ticked`.
    let started =
        Performers.start (Fuaran.MVU.Browser.Live.dom ()) (fun _ -> Tick) key resource

    { started with
        Start =
            fun emit ->
                let running = started.Start emit
                liveTimers <- liveTimers + 1
                report ()

                { new IDisposable with
                    member _.Dispose() =
                        running.Dispose()
                        liveTimers <- liveTimers - 1
                        report () } }

let private view (seconds: int) : TreeView<Msg> =
    Fuaran.stack
        "clock"
        { Defaults.stack with
            Children =
                [ Fuaran.heading
                      "clock-title"
                      { Defaults.heading with
                          Level = 2
                          Text = TextSource.Literal "The clock child" }
                  Fuaran.text "clock-value" (sprintf "Seconds counted while this page was shown: %d." seconds)
                  Fuaran.text
                      "clock-note"
                      "The timer runs only while this child is shown; leave it and the count pauses." ] }
    |> TreeView.ofTree

let private clock: Component<unit, int, Msg, NoEffect, StandardResource, TreeView<Msg>> =
    Component.plain
        (fun () -> 0, [])
        (fun Tick seconds -> seconds + 1, [])
        (fun _ -> Map.ofList [ timerKey, Every("clock", 1000) ])
        view

/// The body the shell's loader links under the id `clock`, erased here where `Msg` is concrete.
let body: ChildBody<unit, TreeView<obj>> =
    ChildBody.erase (fun (_: NoEffect) -> invalidOp "the clock performs no effects") startTimer clock
    |> ChildBody.mapView (TreeView.map box)
