#pragma warning disable RS1035 // Do not use banned APIs
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Newtonsoft.Json;
using LlmTornado;
using LlmTornado.Chat;
using LlmTornado.Code;
using LlmTornado.Models;

namespace AIFunctions.Generator
{
    [Generator]
    public class AIFunctionsGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var methods = context.SyntaxProvider
                .CreateSyntaxProvider(
                    predicate: (s, _) => IsCandidate(s),
                    transform: (ctx, _) => GetMethodInfo(ctx))
                .Where(m => m != null);

            var combined = methods.Combine(context.AnalyzerConfigOptionsProvider);

            context.RegisterSourceOutput(combined, (spc, source) => Execute(spc, source.Left, source.Right));
        }

        private bool IsCandidate(SyntaxNode node)
        {
            return node is MethodDeclarationSyntax m && m.AttributeLists.Count > 0;
        }

        private MethodInfo? GetMethodInfo(GeneratorSyntaxContext context)
        {
            var methodDeclaration = (MethodDeclarationSyntax)context.Node;
            var symbol = context.SemanticModel.GetDeclaredSymbol(methodDeclaration) as IMethodSymbol;

            if (symbol == null) return null;

            var attribute = symbol.GetAttributes()
                .FirstOrDefault(a => a.AttributeClass?.Name == "AIAttribute" ||
                                     a.AttributeClass?.Name == "AI");

            if (attribute == null) return null;

            string prompt = "";
            if (attribute.ConstructorArguments.Length > 0)
            {
                prompt = attribute.ConstructorArguments[0].Value?.ToString() ?? "";
            }

            var signature = symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

            return new MethodInfo
            {
                Name = symbol.Name,
                Namespace = symbol.ContainingNamespace.ToDisplayString(),
                ClassName = symbol.ContainingType.Name,
                ReturnType = symbol.ReturnType.ToDisplayString(),
                Parameters = symbol.Parameters.Select(p => $"{p.Type.ToDisplayString()} {p.Name}").ToList(),
                Prompt = prompt,
                Signature = signature,
                IsStatic = symbol.IsStatic,
                Modifiers = methodDeclaration.Modifiers.ToString(),
                FullSignature = symbol.ToDisplayString()
            };
        }

        private void Execute(SourceProductionContext context, MethodInfo? methodInfo, AnalyzerConfigOptionsProvider optionsProvider)
        {
            if (methodInfo == null) return;

            // We must block here because IIncrementalGenerator is synchronous.
            // Using Task.Run to offload to thread pool and avoid blocking the compiler thread unnecessarily (though arguably redundant).
            // But mainly to allow using async/await inside.
            Task.Run(async () => await GenerateAsync(context, methodInfo, optionsProvider)).GetAwaiter().GetResult();
        }

        private async Task GenerateAsync(SourceProductionContext context, MethodInfo methodInfo, AnalyzerConfigOptionsProvider optionsProvider)
        {
            string projectDir = null;
            if (optionsProvider.GlobalOptions.TryGetValue("build_property.projectdir", out var dir))
            {
                projectDir = dir;
            }

            string cacheKey = ComputeHash(methodInfo.Signature + "|" + methodInfo.Prompt);
            string cachedCode = null;

            if (!string.IsNullOrEmpty(projectDir))
            {
                cachedCode = await ReadCacheAsync(projectDir, cacheKey);
            }

            string generatedBody = cachedCode;

            if (generatedBody == null)
            {
                try
                {
                    var config = new AIConfig();
                    if (!string.IsNullOrEmpty(projectDir))
                    {
                        config = ConfigLoader.Load(projectDir);
                    }
                    else
                    {
                        config.Key = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
                    }

                    if (string.IsNullOrEmpty(config.Key))
                    {
                        generatedBody = "throw new System.NotImplementedException(\"API Key not found. Please set 'ai-functions.secrets.yml' or environment variable.\");";
                    }
                    else
                    {
                        generatedBody = await CallLLMAsync(methodInfo, config);

                        if (!string.IsNullOrEmpty(projectDir) && !string.IsNullOrEmpty(generatedBody))
                        {
                            await WriteCacheAsync(projectDir, cacheKey, generatedBody);
                        }
                    }
                }
                catch (Exception ex)
                {
                     generatedBody = $"throw new System.Exception(\"AI Generation Failed: {ex.Message.Replace("\"", "\\\"").Replace("\n", " ")}\");";
                }
            }

            var source = $@"
using System;

namespace {methodInfo.Namespace}
{{
    partial class {methodInfo.ClassName}
    {{
        {methodInfo.Modifiers} {methodInfo.ReturnType} {methodInfo.Name}({string.Join(", ", methodInfo.Parameters)})
        {{
            {generatedBody}
        }}
    }}
}}
";
            context.AddSource($"{methodInfo.ClassName}.{methodInfo.Name}.g.cs", SourceText.From(source, Encoding.UTF8));
        }

        private async Task<string> ReadCacheAsync(string projectDir, string cacheKey)
        {
            try
            {
                string cacheFile = Path.Combine(projectDir, ".ai_cache", "cache.json");
                if (!File.Exists(cacheFile)) return null;

                for (int i = 0; i < 3; i++)
                {
                    try
                    {
                        using (var stream = new FileStream(cacheFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, true))
                        using (var reader = new StreamReader(stream))
                        {
                            var json = await reader.ReadToEndAsync();
                            var cache = JsonConvert.DeserializeObject<Dictionary<string, string>>(json);
                            if (cache != null && cache.TryGetValue(cacheKey, out var code))
                            {
                                return code;
                            }
                            return null;
                        }
                    }
                    catch (IOException)
                    {
                        await Task.Delay(50);
                    }
                }
            }
            catch { }
            return null;
        }

        private async Task WriteCacheAsync(string projectDir, string cacheKey, string code)
        {
            try
            {
                string cacheDir = Path.Combine(projectDir, ".ai_cache");
                if (!Directory.Exists(cacheDir)) Directory.CreateDirectory(cacheDir);
                string cacheFile = Path.Combine(cacheDir, "cache.json");

                for (int i = 0; i < 5; i++)
                {
                    try
                    {
                        using (var stream = new FileStream(cacheFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 4096, true))
                        {
                            Dictionary<string, string> cache = new Dictionary<string, string>();
                            if (stream.Length > 0)
                            {
                                using (var reader = new StreamReader(stream, Encoding.UTF8, false, 1024, true))
                                {
                                    var json = await reader.ReadToEndAsync();
                                    if (!string.IsNullOrWhiteSpace(json))
                                    {
                                        cache = JsonConvert.DeserializeObject<Dictionary<string, string>>(json) ?? new Dictionary<string, string>();
                                    }
                                }
                            }

                            cache[cacheKey] = code;

                            stream.Seek(0, SeekOrigin.Begin);
                            stream.SetLength(0);
                            using (var writer = new StreamWriter(stream, Encoding.UTF8, 1024, true))
                            {
                                await writer.WriteAsync(JsonConvert.SerializeObject(cache, Formatting.Indented));
                            }
                        }
                        return;
                    }
                    catch (IOException)
                    {
                        await Task.Delay(50);
                    }
                }
            }
            catch { }
        }

        private async Task<string> CallLLMAsync(MethodInfo info, AIConfig config)
        {
            LLmProviders provider = LLmProviders.OpenAi;
            if (Enum.TryParse<LLmProviders>(config.Provider, true, out var p))
            {
                provider = p;
            }

            var api = new TornadoApi(provider, config.Key);

            var chat = api.Chat.CreateConversation(config.Model);

            string systemPrompt = "You are an expert C# developer. You are writing the implementation of a partial method. Output ONLY the code inside the method body. No markdown, no class definition, no signature. Just the code.";
            string userPrompt = $@"
Method Signature: {info.Modifiers} {info.ReturnType} {info.Name}({string.Join(", ", info.Parameters)})
Requirements: {info.Prompt}

Implement the method body.";

            chat.AppendSystemMessage(systemPrompt);
            chat.AppendUserInput(userPrompt);

            // Get string response directly
            string code = await chat.GetResponse();

            // Extract code from markdown block if present
            var match = Regex.Match(code, @"```(?:csharp)?\s*(.*?)\s*```", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            if (match.Success)
            {
                code = match.Groups[1].Value;
            }

            return code.Trim();
        }

        private string ComputeHash(string input)
        {
            using (var md5 = MD5.Create())
            {
                var bytes = md5.ComputeHash(Encoding.UTF8.GetBytes(input));
                return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
            }
        }

        private class MethodInfo
        {
            public string Name;
            public string Namespace;
            public string ClassName;
            public string ReturnType;
            public List<string> Parameters;
            public string Prompt;
            public string Signature;
            public bool IsStatic;
            public string Modifiers;
            public string FullSignature;
        }
    }
}
