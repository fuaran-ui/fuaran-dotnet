module Fuaran.UI.Profiles.Tests.ProfileTests

open System
open System.IO
open System.Text
open System.Text.Json
open System.Text.RegularExpressions
open Expecto
open global.Json.Schema
open Fuaran.UI.KindPolicy
open Fuaran.UI.Ops
open Fuaran.UI.Profiles

[<Literal>]
let PublishingSchemaByteBudget = 40000

[<Literal>]
let PublishingDescriptionByteBudget = 4000

let private profilesPackageDir =
    Path.GetFullPath(Path.Combine(__SOURCE_DIRECTORY__, "..", "Fuaran.UI.Profiles"))

let private publishingDir = Path.Combine(profilesPackageDir, "profiles")

let private publishingProfilePath =
    Path.Combine(publishingDir, "publishing.profile.json")

let private publishingSchemaPath =
    Path.Combine(publishingDir, "publishing.schema.json")

let private publishingDescriptionPath =
    Path.Combine(publishingDir, "publishing.description.md")

let private profileSourcePath = Path.Combine(profilesPackageDir, "Profile.fs")

let private jsonDocOptions = JsonDocumentOptions(MaxDepth = 512)

let private evaluateSchema (schema: JsonSchema) (wireJson: string) : bool =
    use doc = JsonDocument.Parse(wireJson, jsonDocOptions)
    let res = schema.Evaluate(doc.RootElement, EvaluationOptions())
    res.IsValid

let private loadedPublishing =
    lazy
        (let raw = File.ReadAllText(publishingProfilePath, Encoding.UTF8)

         match Profile.load raw with
         | Ok p -> p
         | Error e -> failtestf "publishing.profile.json failed to load: %A" e)

let private generatedPublishingSchema =
    lazy (JsonSchema.FromText(Profile.generateToolSchema loadedPublishing.Value))

let private expectAdmitted (profile: LoadedProfile) (schema: JsonSchema) (label: string) (wireJson: string) : unit =
    match Profile.decodeNode profile wireJson with
    | Ok _ -> ()
    | Error err -> failtestf "%s: expected decodeNode Ok, got Error: %s (%A)" label err.Message err

    Expect.isTrue (evaluateSchema schema wireJson) $"{label}: expected generated JSON Schema to accept payload"

let private expectRefusedAndSchemaRejected
    (profile: LoadedProfile)
    (schema: JsonSchema)
    (expectedCode: ProfileDecodeErrorCode)
    (expectedConstruct: string)
    (label: string)
    (wireJson: string)
    : unit =
    let pName = Profile.name profile

    match Profile.decodeNode profile wireJson with
    | Ok _ ->
        failtestf "%s: expected refusal (%A '%s'), but decodeNode returned Ok" label expectedCode expectedConstruct
    | Error err ->
        Expect.equal err.Code expectedCode $"{label}: refusal code"
        Expect.equal err.Profile pName $"{label}: refusal profile field"
        Expect.equal err.Construct (Some expectedConstruct) $"{label}: refusal offending construct"
        Expect.stringContains err.Message pName $"{label}: refusal message names profile"
        Expect.stringContains err.Message expectedConstruct $"{label}: refusal message names construct"

    Expect.isFalse (evaluateSchema schema wireJson) $"{label}: expected generated JSON Schema to reject payload"

// ─── Minimal valid building blocks for publishing probes ────────────────────

let private refTransformJson (handle: string) (stepsJson: string) : string =
    sprintf """{"$type":"Transform","pipeline":[%s],"source":{"ref":"%s"}}""" stepsJson handle

let private minimalChartWithField (extraFieldJson: string) : string =
    let suffix = if extraFieldJson = "" then "" else "," + extraFieldJson

    sprintf
        """{"id":"c1","kind":{"$type":"Chart","kind":"Bar","source":{"$type":"Query","name":"sales"},"xField":"region","yFields":["revenue"]%s}}"""
        suffix

let private minimalGridWithField (extraFieldJson: string) : string =
    let suffix = if extraFieldJson = "" then "" else "," + extraFieldJson

    sprintf
        """{"id":"g1","kind":{"$type":"DataGrid","columns":[{"field":"region","kind":{"$type":"Text"},"label":"Region"}],"source":{"$type":"Query","name":"sales"}%s}}"""
        suffix

[<Tests>]
let codecAndLoadTests =
    testList
        "Profile document codec & type-model load check"
        [ test
              "Profile.fs holds no node kind, node field, binding, data-source, pipeline verb or expression form string literal" {
              let source = File.ReadAllText(profileSourcePath, Encoding.UTF8)
              let vocab = SchemaGen.languageVocabulary

              // Strip line comments before extracting quoted string literals.
              let withoutComments =
                  source.Split('\n')
                  |> Array.map (fun line ->
                      let trimmed = line.TrimStart()

                      if trimmed.StartsWith("//", StringComparison.Ordinal) then
                          ""
                      else
                          line)
                  |> String.concat "\n"

              let literals =
                  [ for m in Regex.Matches(withoutComments, "\"((?:[^\"\\\\]|\\\\.)*)\"") -> m.Groups[1].Value ]
                  |> Set.ofList

              let forbiddenVocabulary =
                  Set.unionMany
                      [ vocab.Kinds |> Map.toList |> List.map fst |> Set.ofList
                        vocab.NodeFields
                        vocab.Bindings
                        vocab.DataSources
                        vocab.PipelineVerbs
                        vocab.ExprForms ]

              let leaked = Set.intersect literals forbiddenVocabulary
              Expect.isEmpty (Set.toList leaked) $"Profile.fs must hold zero vocabulary names, found: %A{leaked}"
          }

          test "encodeDocument and decodeDocument round-trip losslessly and reject malformed documents" {
              let doc = Profile.document loadedPublishing.Value
              let encoded = Profile.encodeDocument doc

              match Profile.decodeDocument encoded with
              | Error e -> failtestf "round-trip decode failed: %A" e
              | Ok roundTripped ->
                  Expect.equal roundTripped doc "round-tripped ProfileDocument equals input"
                  Expect.equal (Profile.encodeDocument roundTripped) encoded "encodeDocument is idempotent"

              match Profile.decodeDocument "{not json" with
              | Error e -> Expect.equal e.Code ProfileCodecErrorCode.MalformedJson "malformed JSON refused"
              | Ok _ -> failtest "expected malformed JSON refusal"

              match Profile.decodeDocument """{"$type":"OtherDoc","version":1}""" with
              | Error e -> Expect.equal e.Code ProfileCodecErrorCode.WrongType "wrong $type refused"
              | Ok _ -> failtest "expected wrong $type refusal"

              let wrongVer = encoded.Replace("\"version\":1", "\"version\":2")

              match Profile.decodeDocument wrongVer with
              | Error e -> Expect.equal e.Code ProfileCodecErrorCode.UnsupportedVersion "unsupported version refused"
              | Ok _ -> failtest "expected unsupported version refusal"

              let unknownMember = "{\"extraKey\":true," + encoded.Substring(1)

              match Profile.decodeDocument unknownMember with
              | Error e -> Expect.equal e.Code ProfileCodecErrorCode.UnknownMember "unknown member refused"
              | Ok _ -> failtest "expected unknown member refusal"

              let dupEntry =
                  encoded.Replace("""["Expr","Query","Transform"]""", """["Query","Query"]""")

              match Profile.decodeDocument dupEntry with
              | Error e -> Expect.equal e.Code ProfileCodecErrorCode.DuplicateEntry "duplicate list entry refused"
              | Ok _ -> failtest "expected duplicate list entry refusal"
          }

          test "load refuses unknown constructs and missing required wire fields by name" {
              let baseDoc = Profile.document loadedPublishing.Value

              let checkLoadError expectedCode expectedConstruct mutated =
                  let json = Profile.encodeDocument mutated

                  match Profile.load json with
                  | Ok _ -> failtestf "expected load error %A ('%s'), got Ok" expectedCode expectedConstruct
                  | Error err ->
                      Expect.equal err.Code expectedCode $"load error code for '{expectedConstruct}'"
                      Expect.equal err.Profile baseDoc.Name "load error names profile"
                      Expect.equal err.Construct expectedConstruct "load error names offending construct"
                      Expect.stringContains err.Message baseDoc.Name "message names profile"
                      Expect.stringContains err.Message expectedConstruct "message names construct"

              checkLoadError
                  ProfileLoadErrorCode.UnknownKind
                  "ImaginaryWidget"
                  { baseDoc with
                      Kinds = Map.add "ImaginaryWidget" [ "label" ] baseDoc.Kinds }

              checkLoadError
                  ProfileLoadErrorCode.UnknownField
                  "imaginaryAxis"
                  { baseDoc with
                      Kinds = Map.add "Chart" ("imaginaryAxis" :: baseDoc.Kinds["Chart"]) baseDoc.Kinds }

              checkLoadError
                  ProfileLoadErrorCode.UnknownNodeField
                  "extraAttributes"
                  { baseDoc with
                      NodeFields = "extraAttributes" :: baseDoc.NodeFields }

              checkLoadError
                  ProfileLoadErrorCode.MissingRequiredField
                  "level"
                  { baseDoc with
                      Kinds = Map.add "Heading" [ "text" ] baseDoc.Kinds }

              checkLoadError
                  ProfileLoadErrorCode.MissingRequiredField
                  "on | stateKey"
                  { baseDoc with
                      Kinds = Map.add "Switch" [ "cases"; "default" ] baseDoc.Kinds }

              checkLoadError
                  ProfileLoadErrorCode.UnknownBinding
                  "Telepathy"
                  { baseDoc with
                      Bindings = "Telepathy" :: baseDoc.Bindings }

              checkLoadError
                  ProfileLoadErrorCode.UnknownDataSource
                  "inlineSql"
                  { baseDoc with
                      DataSources = [ "inlineSql" ] }

              checkLoadError
                  ProfileLoadErrorCode.UnknownPipelineVerb
                  "hypercube"
                  { baseDoc with
                      PipelineVerbs = "hypercube" :: baseDoc.PipelineVerbs }

              checkLoadError
                  ProfileLoadErrorCode.UnknownExprForm
                  "quantumLambda"
                  { baseDoc with
                      ExprForms = "quantumLambda" :: baseDoc.ExprForms }

              checkLoadError ProfileLoadErrorCode.EmptyKinds "kinds" { baseDoc with Kinds = Map.empty }

              checkLoadError ProfileLoadErrorCode.EmptyBindings "bindings" { baseDoc with Bindings = [] }

              checkLoadError
                  ProfileLoadErrorCode.EmptyDataSources
                  "dataSources"
                  { baseDoc with
                      Bindings = [ "Transform" ]
                      DataSources = [] }

              checkLoadError
                  ProfileLoadErrorCode.EmptyExprForms
                  "exprForms"
                  { baseDoc with
                      Bindings = [ "Expr" ]
                      ExprForms = [ "col" ] }
          } ]

[<Tests>]
let publishingAdmittedAndExcludedTests =
    testList
        "publishing profile — admitted constructs decode & validate; excluded constructs are refused by name & schema-rejected"
        [ test
              "every admitted node kind, node trait, binding form, relational pipeline verb and expression form decodes and schema-validates" {
              let prof = loadedPublishing.Value
              let schema = generatedPublishingSchema.Value

              // 1. Heading + all 4 admitted optional node-envelope fields (accessibility, style, tooltip, visible)
              let headingWithTraits =
                  """{"accessibility":{"label":{"$type":"Query","name":"h_label"},"role":"heading","speak":"Quarterly output"},"id":"h1","kind":{"$type":"Heading","level":1,"text":"Quarterly output"},"style":{"appearance":"Subtle","direction":"ltr","emphasis":"Loud","role":"Lede","surface":"Canvas","tone":"Info","voice":"Display","weight":"Spacious"},"tooltip":{"$type":"Literal","text":"Headline figure"},"visible":{"$type":"Expr","expr":{"$type":"lit","cell":{"$type":"Bool","value":true}}}}"""

              expectAdmitted prof schema "Heading + 4 node traits" headingWithTraits

              // 2. Markdown with citations, Callout, Fact with reference, Metric with comparisons & Expr/Transform bindings
              let summaryBox =
                  """{"id":"root","kind":{"$type":"Box","breakBefore":true,"children":["""
                  + """{"id":"md1","kind":{"$type":"Markdown","citations":[{"label":"Table 1A","name":"ons1","reference":"ref:ons:2026q3"}],"text":"Output rose in Q3 [@ons1]."}},"""
                  + """{"id":"cal1","kind":{"$type":"Callout","body":{"$type":"Bound","binding":{"$type":"Query","name":"caveat_text"}},"heading":"Seasonal adjustment","icon":"info"}},"""
                  + """{"id":"fact1","kind":{"$type":"Fact","help":"Chained volume measure","icon":"check","label":"Reference year","reference":"ref:ons:base-year","value":"2023 = 100"}},"""
                  + """{"id":"met1","kind":{"$type":"Metric","comparisons":[{"format":{"$type":"Percent","decimals":1},"label":"YoY","polarity":"HigherIsBetter","value":{"$type":"Query","name":"yoy_rate"}}],"format":{"$type":"Currency","code":"GBP","decimals":1,"locale":{"$type":"Explicit","tag":"en-GB"}},"icon":"trending-up","label":"Gross value added","subtext":"Seasonally adjusted","trend":{"$type":"Expr","expr":{"$type":"quotient","dividend":{"$type":"param","name":"num"},"divisor":{"$type":"param","name":"den"},"rounding":{"mode":"half-even","scale":4}},"params":[{"field":"delta","from":{"$type":"Query","name":"summary"},"name":"num"},{"field":"prior","from":{"$type":"Query","name":"summary"},"name":"den"}]},"trendFormat":{"$type":"Percent","decimals":2},"trendPolarity":"HigherIsBetter","value":{"$type":"Transform","pipeline":[{"$type":"groupBy","aggs":[{"fn":"sum","name":"total","of":"gva"}],"keys":[]}],"source":{"ref":"regional_gva"}}}}"""
                  + """],"heading":"Regional summary","keepTogether":true,"layout":{"$type":"Grid","cols":2,"gap":16,"templateColumns":"1fr 1fr"},"role":"Section"}}"""

              expectAdmitted prof schema "Box (Grid) + Markdown + Callout + Fact + Metric" summaryBox

              // Box layouts: Flex, Masonry, Auto
              expectAdmitted
                  prof
                  schema
                  "Box Flex"
                  """{"id":"bf","kind":{"$type":"Box","children":[],"layout":{"$type":"Flex","direction":"Vertical","gap":12,"wrap":true}}}"""

              expectAdmitted
                  prof
                  schema
                  "Box Masonry"
                  """{"id":"bm","kind":{"$type":"Box","children":[],"layout":{"$type":"Masonry","cols":3,"gap":12}}}"""

              expectAdmitted
                  prof
                  schema
                  "Box Auto"
                  """{"id":"ba","kind":{"$type":"Box","children":[],"layout":{"$type":"Auto"}}}"""

              // 3. Chart with rich publishing fields + Transform over live Query source
              let richChart =
                  """{"id":"ch1","kind":{"$type":"Chart","annotations":[{"$type":"ReferenceLine","label":"Target","value":100.0},{"$type":"EventMarker","at":{"$type":"Date","iso":"2026-06-01"},"label":"Revision"},{"$type":"RangeBand","label":"Band","range":{"$type":"ValueRange","from":95.0,"to":105.0}}],"binEndField":"bin_hi","centreLabel":"Total","curve":"monotoneCubic","dataLabels":"Ends","exportable":true,"facetField":"sector","factField":"fact_id","groupField":"cohort","innerRadius":0.5,"interval":{"high":"ci_high","low":"ci_low"},"kind":"Line","legendPosition":"Bottom","markers":true,"normalized":false,"orientation":"Vertical","outlierField":"is_outlier","pathField":"step_order","scale":{"$type":"Diverging","max":10.0,"midpoint":0.0,"min":-10.0},"series":[{"axis":"Primary","factField":"fact_id","field":"actual","interval":{"high":"ci_high","low":"ci_low"},"kind":"Line","label":"Actual","role":"Actual","stackGroup":"g1"}],"sizeField":"weight","sortBy":{"direction":"asc","field":"period"},"source":{"$type":"Transform","pipeline":[{"$type":"sort","by":[{"column":"period","dir":"asc"}]}],"source":{"$type":"Query","name":"series_handle"}},"stacked":false,"subtitle":"2020-2026","title":"Output index","valueFormat":{"$type":"Number","decimals":1},"withheldField":"suppressed","xField":"period","xScale":"Temporal","xTitle":"Quarter","y2Format":{"$type":"Percent","decimals":1},"y2Scale":{"$type":"IncludeZero"},"y2Title":"Share","yFields":["actual"],"yScale":{"$type":"FitData"},"yTitle":"Index"}}"""

              expectAdmitted prof schema "Chart with all 36 admitted fields" richChart

              // 4. DataGrid with all 7 admitted fields
              let richGrid =
                  """{"id":"dg1","kind":{"$type":"DataGrid","columns":[{"field":"sector","kind":{"$type":"Text"},"label":"Sector","sortable":true,"width":{"$type":"Flex","weight":2.0}},{"field":"status","kind":{"$type":"TonedPill","default":"Subdued","field":"status","map":{"revised":"Warning"}},"label":"Status"},{"field":"gva","format":{"$type":"Number","decimals":1},"kind":{"$type":"Numeric"},"label":"GVA","sortable":true,"width":{"$type":"Fixed","pixels":120}},{"field":"as_of","kind":{"$type":"Date"},"label":"Published","width":{"$type":"Auto"}}],"defaultSort":{"column":2,"direction":"desc"},"exportable":true,"keepRowsTogether":true,"repeatHeader":true,"rowKeyField":"sector","source":{"$type":"Query","name":"sector_table"}}}"""

              expectAdmitted prof schema "DataGrid with all 7 admitted fields" richGrid

              // 5. All 14 admitted relational pipeline verbs + all 14 admitted expression forms
              let allRelationalSteps =
                  String.concat
                      ","
                      [ """{"$type":"filter","pred":{"$type":"binary","left":{"$type":"not","expr":{"$type":"isNull","expr":{"$type":"col","name":"amount"}}},"op":"and","right":{"$type":"in","expr":{"$type":"col","name":"region"},"items":[{"$type":"lit","cell":{"$type":"Str","value":"North"}}]}}}"""
                        """{"$type":"derive","expr":{"$type":"rounded","expr":{"$type":"quotient","dividend":{"$type":"convert","expr":{"$type":"coalesce","exprs":[{"$type":"col","name":"amount"},{"$type":"param","name":"fallback_amt"}]},"unit":"km"},"divisor":{"$type":"case","cases":[{"then":{"$type":"apply","args":[{"$type":"cast","expr":{"$type":"col","name":"denom"},"type":"float"}],"fn":"abs"},"when":{"$type":"binary","left":{"$type":"col","name":"denom"},"op":"gt","right":{"$type":"lit","cell":{"$type":"Int","value":0}}}}],"else":{"$type":"lit","cell":{"$type":"Float","value":1.0}}},"rounding":{"mode":"half-even","scale":4}},"rounding":{"mode":"half-up","scale":2}},"name":"norm_rate"}"""
                        """{"$type":"join","how":"left","on":[{"a":"region","b":"code"}],"source":{"ref":"regions","schema":[]}}"""
                        """{"$type":"window","as":"running","fn":"cumulSum","of":"norm_rate","orderBy":[{"column":"period","dir":"asc"}],"partitionBy":["region"]}"""
                        """{"$type":"project","columns":[{"a":"region","b":"region"},{"a":"period","b":"period"},{"a":"norm_rate","b":"norm_rate"}]}"""
                        """{"$type":"union","source":{"ref":"archive_rows"}}"""
                        """{"$type":"intersect","source":{"ref":"approved_rows"}}"""
                        """{"$type":"except","source":{"ref":"embargoed_rows"}}"""
                        """{"$type":"distinct"}"""
                        """{"$type":"pivot","agg":"sum","index":["period"],"on":"region","values":"norm_rate"}"""
                        """{"$type":"unpivot","idVars":["period"],"valueVars":["North"]}"""
                        """{"$type":"groupBy","aggs":[{"fn":"mean","name":"avg_val","of":"value"}],"keys":["period"]}"""
                        """{"$type":"sort","by":[{"column":"period","dir":"desc"}]}"""
                        """{"$type":"limit","n":12,"offset":0}""" ]

              let pipelineChart =
                  sprintf
                      """{"id":"cp","kind":{"$type":"Chart","kind":"Bar","source":{"$type":"Transform","params":[{"from":{"$type":"Query","name":"default_amt"},"name":"fallback_amt"}],"pipeline":[%s],"source":{"ref":"raw_observations"}},"xField":"period","yFields":["avg_val"]}}"""
                      allRelationalSteps

              expectAdmitted prof schema "All 14 relational verbs and 14 expression forms" pipelineChart
          }

          test "every excluded node kind is refused by name and rejected by the generated schema" {
              let prof = loadedPublishing.Value
              let schema = generatedPublishingSchema.Value

              let excludedFixtures =
                  [ "Badge", """{"id":"n1","kind":{"$type":"Badge","label":"New"}}"""
                    "Button", """{"id":"n1","kind":{"$type":"Button","label":"Run","onClick":{"$type":"Print"}}}"""
                    "CodeBlock", """{"id":"n1","kind":{"$type":"CodeBlock","code":"x = 1"}}"""
                    "Custom", """{"id":"n1","kind":{"$type":"Custom","componentId":"c","moduleId":"m","props":{}}}"""
                    "Disclosure", """{"id":"n1","kind":{"$type":"Disclosure","children":[],"heading":"More"}}"""
                    "Divider", """{"id":"n1","kind":{"$type":"Divider"}}"""
                    "Drawing",
                    """{"id":"n1","kind":{"$type":"Drawing","shapes":[],"viewBox":{"height":10.0,"minX":0.0,"minY":0.0,"width":10.0}}}"""
                    "Embed", """{"id":"n1","kind":{"$type":"Embed","src":{"$type":"Query","name":"u"},"title":"Doc"}}"""
                    "ErrorBoundary",
                    """{"id":"n1","kind":{"$type":"ErrorBoundary","child":{"id":"c","kind":{"$type":"Heading","level":1,"text":"A"}},"fallback":{"id":"f","kind":{"$type":"Heading","level":1,"text":"B"}}}}"""
                    "FileUpload", """{"id":"n1","kind":{"$type":"FileUpload","label":"Upload"}}"""
                    "Filters",
                    """{"id":"n1","kind":{"$type":"Filters","items":[{"kind":{"$type":"Text","value":{"$type":"Query","name":"q"}},"label":"Search","name":"q"}]}}"""
                    "Form",
                    """{"id":"n1","kind":{"$type":"Form","fields":[],"onSubmit":{"$type":"Print"},"submitLabel":"Save"}}"""
                    "FragmentDecl",
                    """{"id":"n1","kind":{"$type":"FragmentDecl","body":{"id":"b","kind":{"$type":"Heading","level":1,"text":"T"}},"name":"frag"}}"""
                    "FragmentRef", """{"id":"n1","kind":{"$type":"FragmentRef","name":"frag"}}"""
                    "Icon", """{"id":"n1","kind":{"$type":"Icon","icon":"info"}}"""
                    "Image",
                    """{"id":"n1","kind":{"$type":"Image","alt":"pic","src":{"$type":"Query","name":"img_url"}}}"""
                    "LabelValueRow",
                    """{"id":"n1","kind":{"$type":"LabelValueRow","label":"K","value":{"$type":"Query","name":"v"}}}"""
                    "Link",
                    """{"id":"n1","kind":{"$type":"Link","href":{"$type":"Query","name":"url"},"label":"Open"}}"""
                    "List", """{"id":"n1","kind":{"$type":"List","items":["a","b"],"ordered":false}}"""
                    "Map",
                    """{"id":"n1","kind":{"$type":"Map","centreLatitude":51.5,"centreLongitude":-0.1,"source":{"$type":"Query","name":"pts"},"zoom":10}}"""
                    "Math", """{"id":"n1","kind":{"$type":"Math","display":"Inline","source":"x^2"}}"""
                    "Media",
                    """{"id":"n1","kind":{"$type":"Media","kind":{"$type":"Audio"},"label":"Clip","src":{"$type":"Query","name":"clip"}}}"""
                    "Modal",
                    """{"id":"n1","kind":{"$type":"Modal","children":[],"heading":"Dialog","open":{"$type":"Query","name":"is_open"}}}"""
                    "Mount",
                    """{"id":"n1","kind":{"$type":"Mount","capabilities":[],"channel":{"direction":"OutOnly"},"scopeId":"guest1"}}"""
                    "Progress", """{"id":"n1","kind":{"$type":"Progress","fraction":{"$type":"Query","name":"pct"}}}"""
                    "ScrollArea", """{"id":"n1","kind":{"$type":"ScrollArea","children":[],"orientation":"Vertical"}}"""
                    "Select",
                    """{"id":"n1","kind":{"$type":"Select","label":"Pick","source":{"$type":"Query","name":"opts"},"value":{"$type":"Query","name":"sel"}}}"""
                    "Skeleton", """{"id":"n1","kind":{"$type":"Skeleton","rows":3}}"""
                    "Sparkline",
                    """{"id":"n1","kind":{"$type":"Sparkline","source":{"$type":"Query","name":"spark"}}}"""
                    "SplitPanel",
                    """{"id":"n1","kind":{"$type":"SplitPanel","children":[{"id":"l","kind":{"$type":"Heading","level":2,"text":"L"}},{"id":"r","kind":{"$type":"Heading","level":2,"text":"R"}}]}}"""
                    "Stepper",
                    """{"id":"n1","kind":{"$type":"Stepper","activeStep":{"$type":"Query","name":"step"},"children":[{"id":"s1","kind":{"$type":"Heading","level":2,"text":"S1"}}]}}"""
                    "SummaryList", """{"id":"n1","kind":{"$type":"SummaryList","children":[]}}"""
                    "Switch",
                    """{"id":"n1","kind":{"$type":"Switch","cases":[{"child":{"id":"c","kind":{"$type":"Heading","level":2,"text":"A"}},"match":"a"}],"default":{"id":"d","kind":{"$type":"Heading","level":2,"text":"D"}},"stateKey":"tab"}}"""
                    "Tabs",
                    """{"id":"n1","kind":{"$type":"Tabs","children":[{"id":"t1","kind":{"$type":"Heading","level":2,"text":"T1"}}]}}"""
                    "Text", """{"id":"n1","kind":{"$type":"Text","text":"Plain"}}"""
                    "Toast",
                    """{"id":"n1","kind":{"$type":"Toast","message":"Saved","open":{"$type":"Query","name":"open"}}}"""
                    "Toggle",
                    """{"id":"n1","kind":{"$type":"Toggle","label":"Notify","value":{"$type":"Query","name":"flag"}}}"""
                    "Tree", """{"id":"n1","kind":{"$type":"Tree","items":[{"id":"i1","label":"Root"}]}}""" ]

              let vocabKinds =
                  SchemaGen.languageVocabulary.Kinds |> Map.toList |> List.map fst |> Set.ofList

              let admittedKinds =
                  (Profile.document prof).Kinds |> Map.toList |> List.map fst |> Set.ofList

              let expectedExcluded = Set.difference vocabKinds admittedKinds
              let testedExcluded = excludedFixtures |> List.map fst |> Set.ofList

              Expect.equal testedExcluded expectedExcluded "every excluded NodeKind in the language has a fixture"

              for (kindName, json) in excludedFixtures do
                  expectRefusedAndSchemaRejected
                      prof
                      schema
                      ProfileDecodeErrorCode.KindNotAdmitted
                      kindName
                      $"excluded NodeKind '{kindName}'"
                      json
          }

          test
              "every excluded node field and every excluded field on an admitted kind is refused by name and schema-rejected" {
              let prof = loadedPublishing.Value
              let schema = generatedPublishingSchema.Value

              // Excluded optional node-envelope fields
              expectRefusedAndSchemaRejected
                  prof
                  schema
                  ProfileDecodeErrorCode.NodeFieldNotAdmitted
                  "state"
                  "Node.state"
                  """{"id":"h1","kind":{"$type":"Heading","level":1,"text":"T"},"state":{"onEmpty":{"id":"e","kind":{"$type":"Heading","level":2,"text":"Empty"}}}}"""

              expectRefusedAndSchemaRejected
                  prof
                  schema
                  ProfileDecodeErrorCode.NodeFieldNotAdmitted
                  "fallback"
                  "Node.fallback"
                  """{"fallback":{"id":"fb","kind":{"$type":"Heading","level":2,"text":"Fallback"}},"id":"h1","kind":{"$type":"Heading","level":1,"text":"T"}}"""

              // Undeclared extra member on Node
              expectRefusedAndSchemaRejected
                  prof
                  schema
                  ProfileDecodeErrorCode.UnknownWireMember
                  "unexpectedProp"
                  "Node.unexpectedProp"
                  """{"id":"h1","kind":{"$type":"Heading","level":1,"text":"T"},"unexpectedProp":"x"}"""

              // Box excluded fields (2)
              expectRefusedAndSchemaRejected
                  prof
                  schema
                  ProfileDecodeErrorCode.KindFieldNotAdmitted
                  "keyBindings"
                  "Box.keyBindings"
                  """{"id":"b1","kind":{"$type":"Box","children":[],"keyBindings":[{"action":{"$type":"Print"},"key":"Enter"}],"layout":{"$type":"Auto"}}}"""

              expectRefusedAndSchemaRejected
                  prof
                  schema
                  ProfileDecodeErrorCode.KindFieldNotAdmitted
                  "themeScope"
                  "Box.themeScope"
                  """{"id":"b1","kind":{"$type":"Box","children":[],"layout":{"$type":"Auto"},"themeScope":{"--fuaran-surface":"red"}}}"""

              // Callout excluded fields (2)
              expectRefusedAndSchemaRejected
                  prof
                  schema
                  ProfileDecodeErrorCode.KindFieldNotAdmitted
                  "dismissable"
                  "Callout.dismissable"
                  """{"id":"c1","kind":{"$type":"Callout","body":"Note","dismissable":true}}"""

              expectRefusedAndSchemaRejected
                  prof
                  schema
                  ProfileDecodeErrorCode.KindFieldNotAdmitted
                  "onDismiss"
                  "Callout.onDismiss"
                  """{"id":"c1","kind":{"$type":"Callout","body":"Note","onDismiss":{"$type":"Print"}}}"""

              // Chart excluded fields (6)
              let chartExcluded =
                  [ "brushStateKey", """"brushStateKey":"brush1" """.Trim()
                    "handles",
                    """"handles":[{"label":"H","moves":{"$type":"ReferenceLine","max":2.0,"min":0.0,"value":1.0},"stateKey":"h1"}]"""
                    "onPointClick", """"onPointClick":"<closure>" """.Trim()
                    "regions", """"regions":[{"key":"uk","outline":[[0.0,0.0],[1.0,0.0],[1.0,1.0]]}]"""
                    "showNavigator", """"showNavigator":true"""
                    "viewportStateKey", """"viewportStateKey":"vp1" """.Trim() ]

              for (field, frag) in chartExcluded do
                  expectRefusedAndSchemaRejected
                      prof
                      schema
                      ProfileDecodeErrorCode.KindFieldNotAdmitted
                      field
                      $"Chart.{field}"
                      (minimalChartWithField frag)

              // DataGrid excluded fields (16)
              let gridExcluded =
                  [ "editOpKey", """"editOpKey":"op1" """.Trim()
                    "editStateKey", """"editStateKey":"ed1" """.Trim()
                    "editable", """"editable":true"""
                    "expandedStateKey", """"expandedStateKey":"tree-open" """.Trim()
                    "onRowClick", """"onRowClick":"<closure>" """.Trim()
                    "pageSize", """"pageSize":25"""
                    "pageStateKey", """"pageStateKey":"pg1" """.Trim()
                    "parentKeyField", """"parentKeyField":"parent","rowKeyField":"region" """.Trim()
                    "reorderable", """"reorderable":true"""
                    "rowKey", """"rowKey":"<closure>" """.Trim()
                    "rowTotal", """"rowTotal":{"$type":"Query","name":"tot"}"""
                    "sortStateKey", """"sortStateKey":"srt1" """.Trim()
                    "staticRows", """"staticRows":{"headers":["Region"],"rows":[["North"]]}"""
                    "transferInKey", """"transferInKey":"xfer" """.Trim()
                    "transferOutKey", """"transferOutKey":"xfer" """.Trim()
                    "windowStateKey", """"windowStateKey":"win1" """.Trim() ]

              for (field, frag) in gridExcluded do
                  expectRefusedAndSchemaRejected
                      prof
                      schema
                      ProfileDecodeErrorCode.KindFieldNotAdmitted
                      field
                      $"DataGrid.{field}"
                      (minimalGridWithField frag)
          }

          test
              "every excluded binding form, data-source form, pipeline verb and expression form is refused by name and schema-rejected" {
              let prof = loadedPublishing.Value
              let schema = generatedPublishingSchema.Value

              let metricWithValueBinding (bindingJson: string) =
                  sprintf """{"id":"m1","kind":{"$type":"Metric","label":"Total","value":%s}}""" bindingJson

              // All 10 excluded Binding forms
              let excludedBindings =
                  [ "Static", """{"$type":"Static","value":42.0}"""
                    "State", """{"$type":"State","defaultValue":1.0,"key":"k1"}"""
                    "Filter", """{"$type":"Filter","defaultValue":1.0,"name":"f1"}"""
                    "Selection", """{"$type":"Selection","field":"x","nodeId":"g1"}"""
                    "Computed", """{"$type":"Computed","fn":"<closure>"}"""
                    "Now", """{"$type":"Now","grain":"Day"}"""
                    "I18n", """{"$type":"I18n","args":{},"key":"msg.total"}"""
                    "Local",
                    """{"$type":"Local","flushOn":{"$type":"OnBlur"},"format":"<closure>","initialFrom":{"$type":"Query","name":"q"},"parse":"<closure>"}"""
                    "Format",
                    """{"$type":"Format","format":{"$type":"Number","decimals":1},"locale":{"$type":"Ambient"},"source":{"$type":"Query","name":"q"}}"""
                    "Invoke", """{"$type":"Invoke","args":[{"addr":"a","value":"1"}],"capabilityId":"cap.calc"}""" ]

              let vocabBindings = SchemaGen.languageVocabulary.Bindings
              let admittedBindings = (Profile.document prof).Bindings |> Set.ofList

              Expect.equal
                  (excludedBindings |> List.map fst |> Set.ofList)
                  (Set.difference vocabBindings admittedBindings)
                  "every excluded Binding form in the language is tested"

              for (bName, bJson) in excludedBindings do
                  expectRefusedAndSchemaRejected
                      prof
                      schema
                      ProfileDecodeErrorCode.BindingNotAdmitted
                      bName
                      $"excluded Binding '{bName}'"
                      (metricWithValueBinding bJson)

              // TextSource.I18n is also refused when I18n is excluded
              expectRefusedAndSchemaRejected
                  prof
                  schema
                  ProfileDecodeErrorCode.BindingNotAdmitted
                  "I18n"
                  "TextSource.I18n"
                  """{"id":"h1","kind":{"$type":"Heading","level":1,"text":{"$type":"I18n","args":{},"key":"title.key"}}}"""

              // Excluded DataSource form: embedded columnar table, lenient row-major array, and embedded join operand
              let embeddedColumnarChart =
                  """{"id":"c1","kind":{"$type":"Chart","kind":"Bar","source":{"$type":"Transform","pipeline":[],"source":{"columns":{"region":["N"],"revenue":[10.0]},"schema":[{"name":"region","type":"string"},{"name":"revenue","type":"float"}]}},"xField":"region","yFields":["revenue"]}}"""

              expectRefusedAndSchemaRejected
                  prof
                  schema
                  ProfileDecodeErrorCode.DataSourceNotAdmitted
                  "embedded"
                  "Transform.source embedded columnar table"
                  embeddedColumnarChart

              let rowMajorChart =
                  """{"id":"c1","kind":{"$type":"Chart","kind":"Bar","source":{"$type":"Transform","pipeline":[],"source":[{"region":"N","revenue":10.0}]},"xField":"region","yFields":["revenue"]}}"""

              expectRefusedAndSchemaRejected
                  prof
                  schema
                  ProfileDecodeErrorCode.DataSourceNotAdmitted
                  "embedded"
                  "Transform.source lenient row-major inline rows"
                  rowMajorChart

              let embeddedJoinChart =
                  """{"id":"c1","kind":{"$type":"Chart","kind":"Bar","source":{"$type":"Transform","pipeline":[{"$type":"join","how":"inner","on":[{"a":"region","b":"code"}],"source":{"columns":{"code":["N"]},"schema":[{"name":"code","type":"string"}]}}],"source":{"ref":"sales"}},"xField":"region","yFields":["revenue"]}}"""

              expectRefusedAndSchemaRejected
                  prof
                  schema
                  ProfileDecodeErrorCode.DataSourceNotAdmitted
                  "embedded"
                  "join.source embedded table"
                  embeddedJoinChart

              // All 7 excluded Transform pipeline verbs
              let chartWithStep (stepJson: string) =
                  sprintf
                      """{"id":"c1","kind":{"$type":"Chart","kind":"Bar","source":%s,"xField":"region","yFields":["revenue"]}}"""
                      (refTransformJson "sales" stepJson)

              let fitFieldsJson =
                  """"control":{"maxIter":25,"tol":1e-8},"family":"gaussian","groupBy":[],"intercept":true,"link":"identity","output":"fitted","predictors":[{"expr":{"$type":"col","name":"x"},"name":"x"}],"response":"revenue" """
                      .Trim()

              let excludedVerbs =
                  [ "define",
                    """{"$type":"define","body":{"$type":"lit","cell":{"$type":"Int","value":1}},"name":"f","params":[]}"""
                    "fit", sprintf """{"$type":"fit",%s}""" fitFieldsJson
                    "predict",
                    sprintf
                        """{"$type":"predict","fit":{%s},"model":{"from":"training","source":{"ref":"train"}},"scale":"response"}"""
                        fitFieldsJson
                    "kmeans",
                    """{"$type":"kmeans","features":[{"expr":{"$type":"col","name":"revenue"},"name":"r"}],"groupBy":[],"k":3,"maxIterations":50,"output":"assignments","restarts":3,"seed":"42","silhouette":false,"standardise":true}"""
                    "bootstrap",
                    """{"$type":"bootstrap","aggregates":[{"fn":"mean","name":"m","of":"revenue"}],"groupBy":[],"output":"summary","replicates":100,"seed":"42"}"""
                    "lttb", """{"$type":"lttb","threshold":100,"x":"period","y":"revenue"}"""
                    "envelopeBin", """{"$type":"envelopeBin","buckets":50,"x":"period","y":"revenue"}""" ]

              let vocabVerbs = SchemaGen.languageVocabulary.PipelineVerbs
              let admittedVerbs = (Profile.document prof).PipelineVerbs |> Set.ofList

              Expect.equal
                  (excludedVerbs |> List.map fst |> Set.ofList)
                  (Set.difference vocabVerbs admittedVerbs)
                  "every excluded PipelineVerb in the language is tested"

              for (verbName, stepJson) in excludedVerbs do
                  expectRefusedAndSchemaRejected
                      prof
                      schema
                      ProfileDecodeErrorCode.PipelineVerbNotAdmitted
                      verbName
                      $"excluded PipelineVerb '{verbName}'"
                      (chartWithStep stepJson)

              // All 4 excluded ColExpr forms
              let chartWithDerivedExpr (exprJson: string) =
                  chartWithStep (sprintf """{"$type":"derive","expr":%s,"name":"derived_col"}""" exprJson)

              let excludedExprs =
                  [ "now", """{"$type":"now","grain":"date"}"""
                    "arg", """{"$type":"arg","name":"a"}"""
                    "invoke", """{"$type":"invoke","args":[],"name":"fn1"}"""
                    "interpolate",
                    """{"$type":"interpolate","expr":{"$type":"col","name":"revenue"},"kind":"linear","knots":[[0.0,0.0],[10.0,100.0]],"outside":"clamp"}""" ]

              let vocabExprs = SchemaGen.languageVocabulary.ExprForms
              let admittedExprs = (Profile.document prof).ExprForms |> Set.ofList

              Expect.equal
                  (excludedExprs |> List.map fst |> Set.ofList)
                  (Set.difference vocabExprs admittedExprs)
                  "every excluded ExprForm in the language is tested"

              for (eName, eJson) in excludedExprs do
                  expectRefusedAndSchemaRejected
                      prof
                      schema
                      ProfileDecodeErrorCode.ExprFormNotAdmitted
                      eName
                      $"excluded ExprForm '{eName}'"
                      (chartWithDerivedExpr eJson)
          } ]

[<Tests>]
let driftBudgetAndSecondProfileTests =
    testList
        "publishing artefacts drift & budget check, and second independent profile"
        [ test
              "committed publishing.profile.json, publishing.schema.json and publishing.description.md match fresh generation and stay within budget" {
              let prof = loadedPublishing.Value
              let doc = Profile.document prof

              let committedProfileText = File.ReadAllText(publishingProfilePath, Encoding.UTF8)
              let committedSchemaText = File.ReadAllText(publishingSchemaPath, Encoding.UTF8)
              let committedDescText = File.ReadAllText(publishingDescriptionPath, Encoding.UTF8)

              Expect.isFalse (committedProfileText.Contains '\r') "publishing.profile.json uses LF only"
              Expect.isFalse (committedSchemaText.Contains '\r') "publishing.schema.json uses LF only"
              Expect.isFalse (committedDescText.Contains '\r') "publishing.description.md uses LF only"

              let expectedProfileText = Profile.encodeDocument doc + "\n"
              let expectedSchemaText = Profile.generateToolSchema prof
              let expectedDescText = Profile.generateDescription prof

              Expect.equal
                  committedProfileText
                  expectedProfileText
                  "committed publishing.profile.json equals canonical Profile.encodeDocument output"

              Expect.equal
                  committedSchemaText
                  expectedSchemaText
                  "committed publishing.schema.json equals fresh Profile.generateToolSchema output"

              Expect.equal
                  committedDescText
                  expectedDescText
                  "committed publishing.description.md equals fresh Profile.generateDescription output"

              let fullSchemaBytes = Encoding.UTF8.GetByteCount SchemaGen.wireFormatSchema
              let pubSchemaBytes = Encoding.UTF8.GetByteCount committedSchemaText
              let pubDescBytes = Encoding.UTF8.GetByteCount committedDescText

              Expect.isLessThanOrEqual
                  pubSchemaBytes
                  PublishingSchemaByteBudget
                  $"publishing.schema.json ({pubSchemaBytes} B) fits within the {PublishingSchemaByteBudget} B budget"

              Expect.isLessThanOrEqual
                  pubDescBytes
                  PublishingDescriptionByteBudget
                  $"publishing.description.md ({pubDescBytes} B) fits within the {PublishingDescriptionByteBudget} B budget"

              Expect.isLessThan
                  pubSchemaBytes
                  (fullSchemaBytes / 5)
                  $"publishing.schema.json ({pubSchemaBytes} B) is under one-fifth of the full schema ({fullSchemaBytes} B)"
          }

          test
              "a second, test-only profile with disjoint kinds and Static-only bindings works through the same functions without code change" {
              let staticCardDoc: ProfileDocument =
                  { Version = 1
                    Name = "static-card"
                    Summary = "Compose a compact status card from static text, badges and progress bars."
                    Draft = false
                    Notes = None
                    NodeFields = [ "style" ]
                    Kinds =
                      Map.ofList
                          [ "Badge", [ "label" ]
                            "Box", [ "children"; "layout" ]
                            "Progress", [ "fraction"; "label" ]
                            "Text", [ "text" ] ]
                    Bindings = [ "Static" ]
                    DataSources = []
                    PipelineVerbs = []
                    ExprForms = [] }

              let profileJson = Profile.encodeDocument staticCardDoc

              let loaded =
                  match Profile.load profileJson with
                  | Ok p -> p
                  | Error e -> failtestf "second profile failed to load: %A" e

              Expect.equal (Profile.name loaded) "static-card" "second profile name"

              Expect.isTrue (DecodePolicy.admits (Profile.toDecodePolicy loaded) "Badge") "toDecodePolicy admits Badge"

              Expect.isFalse
                  (DecodePolicy.admits (Profile.toDecodePolicy loaded) "Chart")
                  "toDecodePolicy refuses Chart"

              let schemaText = Profile.generateToolSchema loaded
              let descText = Profile.generateDescription loaded
              let schema = JsonSchema.FromText schemaText

              Expect.stringContains descText "`static-card`" "description names second profile"
              Expect.isFalse (descText.Contains "[draft]") "non-draft profile carries no [draft] tag"

              // Note: with Static admitted, Binding_float and Binding_str remain distinct so a string in Progress.fraction is rejected by the schema too!
              let validCard =
                  """{"id":"card1","kind":{"$type":"Box","children":[{"id":"b1","kind":{"$type":"Badge","label":"Ready"},"style":{"tone":"Success"}},{"id":"t1","kind":{"$type":"Text","text":"All checks completed."}},{"id":"p1","kind":{"$type":"Progress","fraction":{"$type":"Static","value":0.75},"label":"Quota"}}],"layout":{"$type":"Flex","direction":"Vertical","gap":8}}}"""

              expectAdmitted loaded schema "static-card admitted tree" validCard

              // Refuses constructs that WERE admitted in `publishing` (`Heading`, `Query`, `tooltip`, `Progress.caveat`), naming `'static-card'`!
              expectRefusedAndSchemaRejected
                  loaded
                  schema
                  ProfileDecodeErrorCode.KindNotAdmitted
                  "Heading"
                  "static-card refuses Heading"
                  """{"id":"h1","kind":{"$type":"Heading","level":1,"text":"Title"}}"""

              expectRefusedAndSchemaRejected
                  loaded
                  schema
                  ProfileDecodeErrorCode.BindingNotAdmitted
                  "Query"
                  "static-card refuses Query binding"
                  """{"id":"p1","kind":{"$type":"Progress","fraction":{"$type":"Query","name":"pct"}}}"""

              expectRefusedAndSchemaRejected
                  loaded
                  schema
                  ProfileDecodeErrorCode.NodeFieldNotAdmitted
                  "tooltip"
                  "static-card refuses tooltip node field"
                  """{"id":"t1","kind":{"$type":"Text","text":"Hi"},"tooltip":"hint"}"""

              expectRefusedAndSchemaRejected
                  loaded
                  schema
                  ProfileDecodeErrorCode.KindFieldNotAdmitted
                  "caveat"
                  "static-card refuses Progress.caveat"
                  """{"id":"p1","kind":{"$type":"Progress","caveat":"approx","fraction":{"$type":"Static","value":0.5}}}"""

              // Type-specific Binding_float schema preservation when Static is admitted:
              Expect.isFalse
                  (evaluateSchema
                      schema
                      """{"id":"p1","kind":{"$type":"Progress","fraction":{"$type":"Static","value":"not-a-float"}}}""")
                  "static-card schema preserves typed Binding_float payload check"
          } ]
