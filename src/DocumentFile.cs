using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Folio {
    internal sealed class DocumentFile {
        public string PathName, Title, Sample, Saved, Newline = Environment.NewLine;
        string content = "";
        List<string> lineEnds, savedLineEnds;
        public string Text {
            get { return content; }
            set {
                if (lineEnds!=null && content!=value) {
                    if (value==Saved) lineEnds=new List<string>(savedLineEnds);
                    else TrackLineEnds(value);
                }
                content=value;
            }
        }
        public Encoding Encoding = new UTF8Encoding(false, true);
        public byte[] DiskHash;
        public bool Dirty { get { return !String.Equals(Saved, Text, StringComparison.Ordinal); } }
        public DocumentFile(string title, string text, string sample = null) {
            Title = title; Sample = sample; Saved = Text = Normalize(text);
        }
        public static string Normalize(string s) { return s.Replace("\r\n", "\n").Replace('\r', '\n'); }
        // Mixed line endings occur in concatenated notes. Keep the endings on
        // either side of each edit, including changes from the source editor.
        void TrackLineEnds(string next) {
            int prefix=0, suffix=0, before=0;
            while (prefix<content.Length && prefix<next.Length && content[prefix]==next[prefix]) {
                if (content[prefix]=='\n') before++; prefix++;
            }
            while (content.Length-suffix>prefix && next.Length-suffix>prefix && content[content.Length-suffix-1]==next[next.Length-suffix-1]) suffix++;
            int oldCount=0,newCount=0;
            for (int i=prefix;i<content.Length-suffix;i++) if (content[i]=='\n') oldCount++;
            for (int i=prefix;i<next.Length-suffix;i++) if (next[i]=='\n') newCount++;
            if (oldCount>newCount) lineEnds.RemoveRange(before+newCount,oldCount-newCount);
            if (newCount>oldCount) lineEnds.InsertRange(before+oldCount,Enumerable.Repeat(Newline,newCount-oldCount));
        }
        string WithLineEndings() {
            if (lineEnds==null) return Text.Replace("\n",Newline);
            var output=new StringBuilder(Text.Length+lineEnds.Count); int line=0;
            foreach (char c in Text) { if (c=='\n') output.Append(lineEnds[line++]); else output.Append(c); }
            return output.ToString();
        }
        public static bool IsMarkdown(string name) {
            return new[] { ".md", ".markdown", ".mdown", ".mkd", ".mkdn" }.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase);
        }
        static byte[] Hash(byte[] bytes) { using (var sha = SHA256.Create()) return sha.ComputeHash(bytes); }
        public static DocumentFile Open(string path) {
            path = Path.GetFullPath(path);
            var bytes = File.ReadAllBytes(path);
            var doc = new DocumentFile(Path.GetFileName(path), "");
            var encodings = new Encoding[] { new UTF32Encoding(false,true,true), new UTF32Encoding(true,true,true),
                new UnicodeEncoding(false,true,true), new UnicodeEncoding(true,true,true), new UTF8Encoding(true,true) };
            int offset = 0;
            foreach (var encoding in encodings) {
                var mark = encoding.GetPreamble();
                if (bytes.Take(mark.Length).SequenceEqual(mark)) { doc.Encoding = encoding; offset = mark.Length; break; }
            }
            string raw;
            try { raw = doc.Encoding.GetString(bytes, offset, bytes.Length - offset); }
            catch (DecoderFallbackException) {
                if (offset != 0) throw;
                doc.Encoding = Encoding.GetEncoding(1251, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
                raw = doc.Encoding.GetString(bytes);
            }
            int lf = raw.IndexOfAny(new[] { '\r', '\n' });
            if (lf >= 0) doc.Newline = raw[lf] == '\n' ? "\n" : (lf+1 < raw.Length && raw[lf+1] == '\n' ? "\r\n" : "\r");
            doc.Saved = doc.Text = Normalize(raw);
            if (doc.Text.Replace("\n",doc.Newline)!=raw) {
                doc.lineEnds=new List<string>();
                for (int i=0;i<raw.Length;i++) {
                    if (raw[i]=='\n') doc.lineEnds.Add("\n");
                    else if (raw[i]=='\r') {
                        bool pair=i+1<raw.Length && raw[i+1]=='\n'; doc.lineEnds.Add(pair ? "\r\n" : "\r"); if (pair) i++;
                    }
                }
                doc.savedLineEnds=new List<string>(doc.lineEnds);
            }
            doc.PathName = path; doc.DiskHash = Hash(bytes);
            return doc;
        }
        public bool DiskUnchanged() {
            return PathName != null && File.Exists(PathName) && DiskHash.SequenceEqual(Hash(File.ReadAllBytes(PathName)));
        }
        public void Write(string destination) {
            var path = Path.GetFullPath(destination);
            var encoding = Encoding;
            byte[] body;
            string output = WithLineEndings();
            try { body = encoding.GetBytes(output); }
            catch (EncoderFallbackException) { encoding = new UTF8Encoding(false,true); body = encoding.GetBytes(output); }
            byte[] bytes = encoding.GetPreamble().Concat(body).ToArray();
            string temp = Path.Combine(Path.GetDirectoryName(path), ".folio-" + Guid.NewGuid().ToString("N") + ".tmp");
            try {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                    stream.Write(bytes,0,bytes.Length); stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp,path,null); else File.Move(temp,path);
            } finally { if (File.Exists(temp)) File.Delete(temp); }
            Encoding = encoding; PathName = path; Title = Path.GetFileName(path);
            Sample = null; Saved = Text; DiskHash = Hash(bytes);
            if (lineEnds!=null) savedLineEnds=new List<string>(lineEnds);
        }
    }
}
