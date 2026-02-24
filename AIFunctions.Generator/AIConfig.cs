namespace AIFunctions.Generator
{
    public class AIConfig
    {
        public string Provider { get; set; } = "OpenAi";
        public string Model { get; set; } = "gpt-4-turbo";
        public string Key { get; set; }
    }
}
