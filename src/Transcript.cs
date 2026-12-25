using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace ClaudeSessionOverlay
{
    // Reads the end of a session's transcript to find out what Claude is doing right now.
    class Transcript
    {
        const int SmallTail = 256 * 1024, BigTail = 4 * 1024 * 1024;

        readonly string projectsDir, sessionId;
        string path;
        long lastLength = -1;
        DateTime nextLookup = DateTime.MinValue;

        public string Activity = "";   // latest step: tool description or text
        public string LastText = "";   // latest text Claude wrote
        public string LastPrompt = ""; // latest thing the user asked

        public Transcript(string projectsDir, string sessionId)
        {
            this.projectsDir = projectsDir;
            this.sessionId = sessionId;
        }

        public string SessionId { get { return sessionId; } }
        public bool Exists { get { return path != null; } }

        public void Refresh()
        {
            try
            {
                if (path == null && !Locate()) return;
                long length = new FileInfo(path).Length;
                if (length == lastLength) return;
                string tail = ReadTail(length, SmallTail);
                if (!Parse(tail) && length > SmallTail) Parse(ReadTail(length, BigTail));
                lastLength = length;
            }
            catch (FileNotFoundException) { path = null; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        bool Locate()
        {
            if (DateTime.UtcNow < nextLookup) return false;
            nextLookup = DateTime.UtcNow.AddSeconds(5);
            if (!Directory.Exists(projectsDir)) return false;
            foreach (string dir in Directory.GetDirectories(projectsDir))
            {
                string candidate = Path.Combine(dir, sessionId + ".jsonl");
                if (File.Exists(candidate)) { path = candidate; return true; }
            }
            return false;
        }

        string ReadTail(long length, int max)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long start = Math.Max(0, length - max);
                fs.Seek(start, SeekOrigin.Begin);
                var buffer = new byte[(int)(length - start)];
                int read = 0, n;
                while (read < buffer.Length && (n = fs.Read(buffer, read, buffer.Length - read)) > 0) read += n;
                string text = Encoding.UTF8.GetString(buffer, 0, read);
                if (start == 0) return text;
                int firstBreak = text.IndexOf('\n');
                return firstBreak < 0 ? "" : text.Substring(firstBreak + 1);
            }
        }

        // Walks backwards; returns true once an assistant step was found.
        bool Parse(string tail)
        {
            string activity = null, text = null, prompt = null;
            string[] lines = tail.Split('\n');
            for (int i = lines.Length - 1; i >= 0 && (activity == null || text == null || prompt == null); i--)
            {
                string line = lines[i];
                bool isPrompt = line.IndexOf("\"type\":\"last-prompt\"", StringComparison.Ordinal) >= 0;
                bool isAssistant = line.IndexOf("\"type\":\"assistant\"", StringComparison.Ordinal) >= 0;
                if (!isPrompt && !isAssistant) continue;
                var entry = Json.Object(line);
                if (entry == null) continue;
                string type = Json.Str(entry, "type");
                if (type == "last-prompt")
                {
                    if (prompt == null) prompt = Clean(Json.Str(entry, "lastPrompt"));
                    continue;
                }
                object side;
                if (type != "assistant" || (entry.TryGetValue("isSidechain", out side) && true.Equals(side))) continue;
                var message = Json.Child(entry, "message");
                var content = message == null ? null : Json.List(message, "content");
                if (content == null) continue;
                for (int c = content.Count - 1; c >= 0; c--)
                {
                    var block = content[c] as Dictionary<string, object>;
                    if (block == null) continue;
                    string kind = Json.Str(block, "type");
                    if (kind == "text")
                    {
                        string said = Clean(Json.Str(block, "text"));
                        if (said.Length == 0) continue;
                        if (text == null) text = said;
                        if (activity == null) activity = said;
                    }
                    else if (kind == "tool_use" && activity == null) activity = DescribeTool(block);
                }
            }
            if (activity != null) Activity = activity;
            if (text != null) LastText = text;
            if (prompt != null) LastPrompt = prompt;
            return activity != null;
        }

        static string DescribeTool(Dictionary<string, object> block)
        {
            string name = Json.Str(block, "name");
            var input = Json.Child(block, "input") ?? new Dictionary<string, object>();
            string description = Clean(Json.Str(input, "description"));
            if (description.Length > 0) return description;

            if (name == "AskUserQuestion")
            {
                var questions = Json.List(input, "questions");
                var first = questions != null && questions.Count > 0 ? questions[0] as Dictionary<string, object> : null;
                if (first != null) return "Question: " + Clean(Json.Str(first, "question"));
            }
            string file = Json.Str(input, "file_path");
            if (file.Length > 0)
            {
                int slash = file.LastIndexOfAny(new[] { '\\', '/' });
                string verb = name == "Read" ? "Reading" : name == "Write" ? "Writing" : name == "Edit" ? "Editing" : name;
                return verb + " " + file.Substring(slash + 1);
            }
            if (name.StartsWith("mcp__", StringComparison.Ordinal))
                name = name.Substring(name.LastIndexOf("__", StringComparison.Ordinal) + 2).Replace('_', ' ');
            foreach (string key in new[] { "command", "query", "pattern", "url", "skill" })
            {
                string value = Clean(Json.Str(input, key));
                if (value.Length > 0) return name + ": " + value;
            }
            return "Using " + name;
        }

        // First meaningful line, without markdown marks.
        static string Clean(string s)
        {
            foreach (string raw in s.Split('\n'))
            {
                string line = raw.Trim().TrimStart('#', '>', ' ').Replace("**", "").Replace("`", "").Trim();
                if (line.Length == 0 || line.StartsWith("---", StringComparison.Ordinal)) continue;
                return line.Length > 300 ? line.Substring(0, 300) + "…" : line;
            }
            return "";
        }
    }

    static class Json
    {
        public static Dictionary<string, object> Object(string text)
        {
            try
            {
                var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 };
                return js.DeserializeObject(text) as Dictionary<string, object>;
            }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        public static string Str(Dictionary<string, object> o, string key)
        {
            object v;
            return o.TryGetValue(key, out v) && v != null ? v as string ?? Convert.ToString(v) : "";
        }

        public static long Long(Dictionary<string, object> o, string key)
        {
            long n;
            return long.TryParse(Str(o, key), out n) ? n : 0;
        }

        public static Dictionary<string, object> Child(Dictionary<string, object> o, string key)
        {
            object v;
            return o.TryGetValue(key, out v) ? v as Dictionary<string, object> : null;
        }

        public static IList List(Dictionary<string, object> o, string key)
        {
            object v;
            return o.TryGetValue(key, out v) ? v as object[] : null;
        }
    }
}
