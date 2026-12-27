using System;
using System.Threading.Tasks;

namespace CMOptimizer
{
    /// <summary>Fotos das telas para conferência. Só existe quando o projeto é compilado com a constante PREVIA.</summary>
    internal static partial class Snapshots
    {
        public static bool Running { get; private set; }
#if !PREVIA
        public static void Run(string folder, string? theme, string? only) => App.Current.Shutdown();
        public static void Fail(Exception ex) { }
#endif
    }
}
