using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace ViralVelocity.CopilotReady
{
    /// <summary>Encrypts the API key for the current Windows user only.</summary>
    internal static class SecretStore
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ViralVelocity.CopilotReady.v1");

        public static string Protect(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return "";
            var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(bytes);
        }

        public static string Unprotect(string protectedText)
        {
            if (string.IsNullOrEmpty(protectedText)) return "";
            try
            {
                var bytes = ProtectedData.Unprotect(Convert.FromBase64String(protectedText), Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(bytes);
            }
            catch { return ""; }
        }
    }

    /// <summary>Minimal chat-completions client for Azure OpenAI or any OpenAI-compatible endpoint.</summary>
    internal sealed class AiClient
    {
        private readonly CopilotReadySettings settings;
        private readonly string apiKey;

        public AiClient(CopilotReadySettings settings)
        {
            this.settings = settings;
            apiKey = SecretStore.Unprotect(settings.ProtectedKey);
            if (string.IsNullOrEmpty(apiKey)) throw new InvalidOperationException("Set up your AI connection first (AI settings).");
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        }

        private bool IsAzure => string.Equals(settings.Provider, "AzureOpenAI", StringComparison.OrdinalIgnoreCase);

        private string Url
        {
            get
            {
                var root = settings.Endpoint.Trim().TrimEnd('/');
                if (IsAzure)
                    return root + "/openai/deployments/" + Uri.EscapeDataString(settings.Deployment.Trim()) +
                           "/chat/completions?api-version=" + Uri.EscapeDataString(string.IsNullOrWhiteSpace(settings.ApiVersion) ? "2024-10-21" : settings.ApiVersion.Trim());
                return root + "/chat/completions";
            }
        }

        /// <summary>Sends one system + user message and returns the assistant's text.</summary>
        public string Complete(string system, string user)
        {
            var body = new Dictionary<string, object>
            {
                ["messages"] = new object[]
                {
                    new Dictionary<string, object> { ["role"] = "system", ["content"] = system },
                    new Dictionary<string, object> { ["role"] = "user", ["content"] = user }
                },
                ["response_format"] = new Dictionary<string, object> { ["type"] = "json_object" }
            };
            if (!IsAzure) body["model"] = settings.Deployment.Trim();

            var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var payload = Encoding.UTF8.GetBytes(serializer.Serialize(body));

            var req = (HttpWebRequest)WebRequest.Create(Url);
            req.Method = "POST";
            req.ContentType = "application/json";
            req.Timeout = 120000;
            req.ReadWriteTimeout = 120000;
            if (IsAzure) req.Headers["api-key"] = apiKey;
            else req.Headers[HttpRequestHeader.Authorization] = "Bearer " + apiKey;
            using (var s = req.GetRequestStream()) s.Write(payload, 0, payload.Length);

            string json;
            try
            {
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    json = reader.ReadToEnd();
            }
            catch (WebException ex) when (ex.Response != null)
            {
                string detail;
                using (var reader = new StreamReader(ex.Response.GetResponseStream(), Encoding.UTF8)) detail = reader.ReadToEnd();
                var code = (int)((HttpWebResponse)ex.Response).StatusCode;
                throw new InvalidOperationException("The AI endpoint returned " + code + ": " + Shorten(detail, 400), ex);
            }

            var parsed = serializer.Deserialize<Dictionary<string, object>>(json);
            if (parsed.TryGetValue("choices", out var choicesObj) && choicesObj is ArrayList choices && choices.Count > 0 &&
                choices[0] is Dictionary<string, object> first && first.TryGetValue("message", out var msgObj) &&
                msgObj is Dictionary<string, object> msg && msg.TryGetValue("content", out var content))
            {
                return Convert.ToString(content);
            }
            throw new InvalidOperationException("The AI endpoint replied in an unexpected format: " + Shorten(json, 300));
        }

        private static string Shorten(string s, int max) => string.IsNullOrEmpty(s) ? "" : s.Length > max ? s.Substring(0, max) + "…" : s;
    }
}
