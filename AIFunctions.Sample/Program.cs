using System;
using AIFunctions.Abstractions;

namespace AIFunctions.Sample
{
    public partial class Program
    {
        static void Main(string[] args)
        {
            Console.WriteLine("--- AI Functions Demo ---");

            var program = new Program();

            Console.WriteLine("\n[1] Generating Haiku...");
            try
            {
                var haiku = program.GetHaiku();
                Console.WriteLine(haiku);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error: {ex.Message}");
            }

            Console.WriteLine("\n[2] Calculating Fibonacci(10)...");
            try
            {
                var result = program.Fibonacci(10);
                Console.WriteLine($"Result: {result}");
            }
            catch (Exception ex)
            {
                 Console.WriteLine($"Error: {ex.Message}");
            }
        }

        [AI("Write a haiku about artificial intelligence writing code.")]
        public partial string GetHaiku();

        [AI("Calculate the nth fibonacci number recursively.")]
        public partial int Fibonacci(int n);
    }
}
