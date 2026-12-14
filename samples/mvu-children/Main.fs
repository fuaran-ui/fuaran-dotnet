/// The entry (Phase 3178): mount the shell on the `Fuaran.MVU` loop, drawn under the children's loader itself.
module MvuChildren.Main

open Fuaran.MVU
open Fuaran.MVU.React
open Fuaran.UI.Renderer
open Fuaran.UI.MVU

// The adapter, once. This host installs no guest seam of its own, so there is nothing to install before it.
Children.install ()

// The loader, made once over the runtime the shell would otherwise draw under, and drawn under ITSELF: a runtime that
// wrapped it would not be the loader, and the children it drew would be granted nothing.
let private runtime = Children.runtime (BrowserRuntime.create ())

Live.treesWith
    (fun ctx -> { ctx with Runtime = runtime })
    "app-root"
    Fresh
    (Fuaran.MVU.Browser.Live.host ignore)
    Shell.app
    Shell.interpreter
    (Fuaran.MVU.Browser.Live.href ())
|> ignore
