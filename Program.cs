//Bc.Ing.Ján Belák BA(Hons) © 2026
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace RestChatLoadGenerator
{
    class Program
    {
        static int Main(string[] args)
        {
            try
            {
                return RunAsync(args).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                Console.WriteLine("FATAL: " + ex);
                return 1;
            }
        }

        static async Task<int> RunAsync(string[] args)
        {
            var cfg = Config.Parse(args);

            Console.WriteLine("REST Chat Load Generator (C# 7.3 compatible)");
            Console.WriteLine("--------------------------------------------");
            Console.WriteLine("URL      : " + cfg.BaseUrl);
            Console.WriteLine("Clients  : " + cfg.Clients);
            Console.WriteLine("Messages : " + cfg.MessagesPerClient + " per client");
            Console.WriteLine("Delay    : " + cfg.DelayMs + " ms between messages/client");
            Console.WriteLine();

            var http = new HttpClient();
            http.BaseAddress = new Uri(cfg.BaseUrl);
            http.Timeout = TimeSpan.FromSeconds(30);

            var metrics = new Metrics();

            var swTotal = Stopwatch.StartNew();

            var tasks = new List<Task>();
            for (int i = 1; i <= cfg.Clients; i++)
            {
                string user = "Client" + i;
                tasks.Add(RunClientAsync(http, user, cfg, metrics));
            }

            await Task.WhenAll(tasks.ToArray());

            swTotal.Stop();

            double totalSeconds = swTotal.Elapsed.TotalSeconds;
            long totalMsgs = metrics.TotalMessagesSent;
            double throughput = totalMsgs / Math.Max(0.001, totalSeconds);

            double avgLatency = metrics.Latencies.Count == 0 ? 0 : metrics.Latencies.Average();
            double p95Latency = metrics.Latencies.Count == 0 ? 0 : Percentile(metrics.Latencies, 0.95);

            Console.WriteLine("RESULTS");
            Console.WriteLine("-------");
            Console.WriteLine("Total time          : " + totalSeconds.ToString("F2") + " s");
            Console.WriteLine("Total messages sent : " + totalMsgs);
            Console.WriteLine("Throughput          : " + throughput.ToString("F2") + " messages/s");
            Console.WriteLine("Avg latency         : " + avgLatency.ToString("F2") + " ms");
            Console.WriteLine("P95 latency         : " + p95Latency.ToString("F2") + " ms");
            Console.WriteLine("Requests total      : " + metrics.TotalRequests);
            Console.WriteLine("Bytes sent          : " + FormatBytes(metrics.TotalBytesSent));
            Console.WriteLine("Bytes received      : " + FormatBytes(metrics.TotalBytesReceived));
            Console.WriteLine("Total data          : " + FormatBytes(metrics.TotalBytesSent + metrics.TotalBytesReceived));

            http.Dispose();
            return 0;
        }

        static async Task RunClientAsync(HttpClient http, string user, Config cfg, Metrics metrics)
        {
            for (int i = 0; i < cfg.MessagesPerClient; i++)
            {
                var msg = new
                {
                    User = user,
                    Text = "Hello " + i + " from " + user,
                    Kind = "CHAT",
                    TimestampSent = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                };

                string json = JsonConvert.SerializeObject(msg);
                byte[] bodyBytes = Encoding.UTF8.GetBytes(json);

                var content = new ByteArrayContent(bodyBytes);
                content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

                var sw = Stopwatch.StartNew();

                Interlocked.Increment(ref metrics.TotalRequests);
                Interlocked.Add(ref metrics.TotalBytesSent, bodyBytes.Length);

                var resp = await http.PostAsync("api/chat/send", content);
                byte[] respBytes = await resp.Content.ReadAsByteArrayAsync();

                sw.Stop();

                Interlocked.Add(ref metrics.TotalBytesReceived, respBytes.Length);
                Interlocked.Increment(ref metrics.TotalMessagesSent);

                lock (metrics.Latencies)
                {
                    metrics.Latencies.Add(sw.Elapsed.TotalMilliseconds);
                }

                if (cfg.DelayMs > 0)
                    await Task.Delay(cfg.DelayMs);

                content.Dispose();
                resp.Dispose();
            }
        }

        static double Percentile(List<double> values, double p)
        {
            var arr = values.ToArray();
            Array.Sort(arr);
            if (arr.Length == 0) return 0;

            int idx = (int)Math.Ceiling(p * arr.Length) - 1;
            if (idx < 0) idx = 0;
            if (idx >= arr.Length) idx = arr.Length - 1;

            return arr[idx];
        }

        static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("F2") + " KB";
            return (bytes / (1024.0 * 1024.0)).ToString("F2") + " MB";
        }

        class Metrics
        {
            public long TotalRequests = 0;
            public long TotalMessagesSent = 0;
            public long TotalBytesSent = 0;
            public long TotalBytesReceived = 0;

            public List<double> Latencies = new List<double>();
        }

        class Config
        {
            public string BaseUrl;
            public int Clients;
            public int MessagesPerClient;
            public int DelayMs;

            public static Config Parse(string[] args)
            {
                var cfg = new Config();
                cfg.BaseUrl = "http://localhost:6000/";
                cfg.Clients = 10;
                cfg.MessagesPerClient = 100;
                cfg.DelayMs = 50;

                foreach (var a in args)
                {
                    if (a.StartsWith("--url=")) cfg.BaseUrl = EnsureSlash(a.Substring(6));
                    else if (a.StartsWith("--clients=")) cfg.Clients = int.Parse(a.Substring(10));
                    else if (a.StartsWith("--messages=")) cfg.MessagesPerClient = int.Parse(a.Substring(11));
                    else if (a.StartsWith("--delayMs=")) cfg.DelayMs = int.Parse(a.Substring(10));
                }

                cfg.BaseUrl = EnsureSlash(cfg.BaseUrl);
                return cfg;
            }

            static string EnsureSlash(string u)
            {
                if (!u.EndsWith("/")) return u + "/";
                return u;
            }
        }
    }
}