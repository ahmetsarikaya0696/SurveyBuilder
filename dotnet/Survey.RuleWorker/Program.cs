using System.Text.Json;
using Survey.Core;
using Survey.RuleWorker;

// Her süreç tek iş alır. İşletim sistemi sınırları çağıran merkezi servis tarafından uygulanır.
try
{
    using var protocol = Console.OpenStandardOutput();
    Console.SetOut(TextWriter.Null);
    Console.SetError(TextWriter.Null);
    var job = await JsonSerializer.DeserializeAsync<RuleJob>(Console.OpenStandardInput())
        ?? throw new InvalidDataException();
    RuleOutput output;
    if (job.Action == "run")
    {
        output = new([], await RuleCompiler.Execute(job.Assembly!, job.Answers!.Value));
    }
    else if (job.Action is "compile" or "test")
    {
        output = RuleCompiler.Compile(job.Schema!.Value, job.Source!);
        if (job.Action == "test" && output.Assembly is not null)
        {
            try { output = output with { Issues = await RuleCompiler.Execute(output.Assembly, job.Answers!.Value), Assembly = null }; }
            catch (Exception)
            {
                output = new([.. output.Diagnostics.Take(59), new("FV2001", "Kural örnek cevabı işlerken bir istisna oluştu.", 1, 1, true)], []);
            }
        }
    }
    else throw new InvalidDataException();
    await JsonSerializer.SerializeAsync(protocol, output);
    return 0;
}
catch
{
    // İstisna metni kod, cevap veya yığın izi içerebilir.
    return 1;
}
