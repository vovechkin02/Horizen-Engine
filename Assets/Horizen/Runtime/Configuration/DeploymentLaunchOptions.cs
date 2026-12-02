using System;
using System.Globalization;
using System.Net;

namespace Horizen.Configuration
{
    /// <summary>Parses only documented, non-secret deployment options from player command line arguments.</summary>
    public sealed class DeploymentLaunchOptions
    {
        public string Role { get; private set; } = "game";
        public int Port { get; private set; } = 7777;
        public string Address { get; private set; } = "127.0.0.1";
        public string ListenAddress { get; private set; } = "127.0.0.1";

        public static DeploymentLaunchOptions Parse(string[] args)
        {
            if (args == null) throw new ArgumentNullException(nameof(args));
            var result = new DeploymentLaunchOptions();
            var seen = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < args.Length; i++)
            {
                var key = args[i];
                if (key != "-horizenRole" && key != "-horizenPort" && key != "-horizenAddress" && key != "-horizenListenAddress") continue;
                if (!seen.Add(key) || i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]) || args[i + 1].StartsWith("-", StringComparison.Ordinal))
                    throw new ArgumentException("Missing or duplicate deployment option: " + key);
                var value = args[++i];
                switch (key)
                {
                    case "-horizenRole":
                        if (value != "game" && value != "server" && value != "host" && value != "client") throw new ArgumentException("Unknown deployment role.");
                        result.Role = value;
                        break;
                    case "-horizenPort":
                        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port < 1 || port > 65535) throw new ArgumentException("Invalid deployment port.");
                        result.Port = port;
                        break;
                    case "-horizenAddress": result.Address = ParseAddress(value); break;
                    case "-horizenListenAddress": result.ListenAddress = ParseAddress(value); break;
                }
            }
            return result;
        }

        private static string ParseAddress(string value)
        {
            if (value.Length > 64 || !IPAddress.TryParse(value, out var address)) throw new ArgumentException("Deployment addresses must be numeric IP addresses.");
            return address.ToString();
        }
    }
}
