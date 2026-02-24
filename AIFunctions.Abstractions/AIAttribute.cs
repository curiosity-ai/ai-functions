using System;

namespace AIFunctions.Abstractions
{
    /// <summary>
    /// Annotates a partial method to be implemented by an AI source generator.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = false, AllowMultiple = false)]
    public sealed class AIAttribute : Attribute
    {
        /// <summary>
        /// The prompt to use for generating the method implementation.
        /// </summary>
        public string Prompt { get; }

        /// <summary>
        /// Initializes a new instance of the <see cref="AIAttribute"/> class with the specified prompt.
        /// </summary>
        /// <param name="prompt">The prompt describing what the method should do.</param>
        public AIAttribute(string prompt)
        {
            Prompt = prompt;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="AIAttribute"/> class.
        /// The prompt will be derived from the XML documentation summary if available.
        /// </summary>
        public AIAttribute()
        {
            Prompt = "";
        }
    }
}
