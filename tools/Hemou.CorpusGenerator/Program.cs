using Hemou.CorpusGenerator;
using Microsoft.Extensions.Configuration;

var configuration = new ConfigurationBuilder()
    .AddJsonFile("appsettings.json", optional: true)
    .AddEnvironmentVariables()
    .AddCommandLine(args)
    .Build();

var options = new CorpusGeneratorOptions();
configuration.GetSection(CorpusGeneratorOptions.SectionName).Bind(options);

var runner = new CorpusGeneratorRunner();
var manifest = runner.Generate(options);

Console.WriteLine($"Generated {manifest.Files.Count} synthetic corpus files at '{Path.GetFullPath(options.OutputPath)}' (seed={manifest.Seed}).");
