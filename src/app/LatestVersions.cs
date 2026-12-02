using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Freshkit
{
    // Shared between the hover card and options editor. Lookups are lazy, with at most three requests at once.
    internal static class LatestVersions
    {
        sealed class Lookup
        {
            public Task<string> Result;
            public DateTime ExpiresUtc;
        }

        static readonly Dictionary<string, Lookup> cache = new Dictionary<string, Lookup>(StringComparer.OrdinalIgnoreCase);
        static readonly SemaphoreSlim slots = new SemaphoreSlim(3);

        public static Task<string> Get(string source, string id)
        {
            string key = Data.KeyFor(source, id);
            lock (cache)
            {
                Lookup existing;
                if (cache.TryGetValue(key, out existing) && DateTime.UtcNow < existing.ExpiresUtc) return existing.Result;
                var lookup = new Lookup { ExpiresUtc = DateTime.MaxValue };
                cache[key] = lookup;
                lookup.Result = Task.Run(async delegate
                {
                    string version = "";
                    if (await slots.WaitAsync(10000).ConfigureAwait(false))
                    {
                        try
                        {
                            using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(23)))
                                version = SearchIO.Run(deadline.Token, () => Sources.LatestPackageVersion(source, id));
                        }
                        catch (Exception) { }
                        finally { slots.Release(); }
                    }
                    lock (cache) lookup.ExpiresUtc = DateTime.UtcNow.AddSeconds(string.IsNullOrEmpty(version) ? 15 : 600);
                    return version ?? "";
                });
                return lookup.Result;
            }
        }

        public static string Label(string value)
        {
            return value == null ? "Checking latest version…" : value.Length == 0 ? "Latest version unavailable" : "Latest available · " + value;
        }
    }
}
