using System.Text.Json;
using SurveyBuilder.Client;

// Runs against the NuGet package with reflection disabled, as in trimmed WebAssembly.
if (JsonSerializer.IsReflectionEnabledByDefault) throw new Exception("Reflection must be disabled for this consumer check.");
using var schema = JsonDocument.Parse("""
{"display":"form","components":[
  {"type":"radio","key":"choice","label":"Seçim","input":true,"values":[{"value":"yes","label":"Evet"},{"value":"no","label":"Hayır"}],"validate":{"required":true}},
  {"type":"container","key":"group","label":"Grup","input":true,"tree":true,"components":[
    {"type":"textarea","key":"comment","label":"Açıklama","input":true,"validate":{"required":true},"conditional":{"show":true,"when":"choice","eq":"no"}}
  ]}
]}
""");
var answers = new SurveyAnswers(schema.RootElement);
answers.SetText("choice", "no"); answers.SetText("group.comment", "C# response"); answers.Validate();
answers.SetText("choice", "yes"); answers.Validate();
if (answers.ToJson().GetProperty("group").GetProperty("comment").ValueKind != JsonValueKind.Null) throw new Exception("Hidden answer survived.");
Console.WriteLine("PASS NuGet C# validation and conditional serialization with JSON reflection disabled");
