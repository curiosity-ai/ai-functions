using System;
using System.IO;
using System.Linq;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

#pragma warning disable RS1035 // Do not use banned APIs
namespace AIFunctions.Generator
{
    public class ConfigLoader
    {
        public static AIConfig Load(string projectDir)
        {
            var config = new AIConfig();

            // Load ai-functions.yml
            string configFile = Path.Combine(projectDir, "ai-functions.yml");
            if (File.Exists(configFile))
            {
                try
                {
                    var deserializer = new DeserializerBuilder()
                        .WithNamingConvention(CamelCaseNamingConvention.Instance)
                        .IgnoreUnmatchedProperties()
                        .Build();

                    using (var reader = File.OpenText(configFile))
                    {
                        var loadedConfig = deserializer.Deserialize<AIConfig>(reader);
                        if (loadedConfig != null)
                        {
                            if (!string.IsNullOrEmpty(loadedConfig.Provider)) config.Provider = loadedConfig.Provider;
                            if (!string.IsNullOrEmpty(loadedConfig.Model)) config.Model = loadedConfig.Model;
                        }
                    }
                }
                catch { /* Ignore config errors, use defaults */ }
            }

            // Load ai-functions.secrets.yml
            string secretsFile = Path.Combine(projectDir, "ai-functions.secrets.yml");
            if (File.Exists(secretsFile))
            {
                try
                {
                    var deserializer = new DeserializerBuilder()
                        .WithNamingConvention(CamelCaseNamingConvention.Instance)
                        .IgnoreUnmatchedProperties()
                        .Build();

                    using (var reader = File.OpenText(secretsFile))
                    {
                        var secrets = deserializer.Deserialize<AIConfig>(reader);
                        if (secrets != null)
                        {
                            if (!string.IsNullOrEmpty(secrets.Key)) config.Key = secrets.Key;
                        }
                    }
                }
                catch { /* Ignore secret errors */ }
            }

            // Fallback to Env Var
            if (string.IsNullOrEmpty(config.Key))
            {
                config.Key = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
            }

            return config;
        }
    }
}
