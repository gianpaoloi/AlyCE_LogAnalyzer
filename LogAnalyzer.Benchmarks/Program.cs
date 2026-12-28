using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Exporters.Json;
using BenchmarkDotNet.Running;
using LogAnalyzer.Benchmarks;

// dotnet run -c Release --project LogAnalyzer.Benchmarks -- --filter "*"      run the benchmarks
// dotnet run -c Release --project LogAnalyzer.Benchmarks -- charts [results] [out]   build docs/benchmarks from their JSON reports
if (args.Length > 0 && args[0] == "charts")
{
    return ChartWriter.Run(args.Length > 1 ? args[1] : Path.Combine("BenchmarkDotNet.Artifacts", "results"),
                           args.Length > 2 ? args[2] : Path.Combine("docs", "benchmarks"));
}

var config = DefaultConfig.Instance.AddExporter(JsonExporter.Full);
BenchmarkSwitcher.FromAssembly(typeof(LoadScalingBenchmarks).Assembly).Run(args, config);
return 0;
