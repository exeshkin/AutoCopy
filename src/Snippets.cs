using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace Autocopy
{
    [DataContract]
    public sealed class SnippetItem
    {
        [DataMember(Name = "id")]
        public string Id;

        [DataMember(Name = "title")]
        public string Title;

        [DataMember(Name = "text")]
        public string Text;

        [DataMember(Name = "createdUtc")]
        public string CreatedUtc;
    }

    [DataContract]
    public sealed class SnippetFile
    {
        [DataMember(Name = "version")]
        public int Version = 1;

        [DataMember(Name = "items")]
        public List<SnippetItem> Items = new List<SnippetItem>();
    }

    /// <summary>The base: saved text fragments in a JSON file next to the program.</summary>
    internal sealed class Snippets
    {
        public const int MaxTextLength = 1024 * 1024;
        private const int TitleLength = 60;

        private readonly List<SnippetItem> _items = new List<SnippetItem>();

        public string FilePath { get; private set; }

        private Snippets(string path)
        {
            FilePath = path;
        }

        public static Snippets Load(string path)
        {
            Snippets snippets = new Snippets(path);
            if (!File.Exists(path)) return snippets;
            try
            {
                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    SnippetFile file = (SnippetFile)new DataContractJsonSerializer(typeof(SnippetFile)).ReadObject(stream);
                    if (file != null && file.Items != null)
                    {
                        foreach (SnippetItem item in file.Items)
                        {
                            if (item != null && item.Id != null && item.Text != null)
                            {
                                if (item.Title == null) item.Title = MakeTitle(item.Text);
                                if (item.CreatedUtc == null) item.CreatedUtc = DateTime.UtcNow.ToString("o");
                                snippets._items.Add(item);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                // a damaged file must not take the program down: keep it aside and start with an empty base
                Log.Error("base load", ex);
                try { File.Move(path, path + ".damaged-" + DateTime.Now.ToString("yyyyMMdd-HHmmss")); }
                catch { }
            }
            return snippets;
        }

        /// <summary>Newest first.</summary>
        public IList<SnippetItem> Items
        {
            get
            {
                List<SnippetItem> view = new List<SnippetItem>(_items);
                // oldest first, so that newly added snippets go to the end of the list
                view.Sort(delegate(SnippetItem a, SnippetItem b) { return string.CompareOrdinal(a.CreatedUtc, b.CreatedUtc); });
                return view;
            }
        }

        public SnippetItem FindByText(string text)
        {
            foreach (SnippetItem item in _items)
                if (string.Equals(item.Text, text, StringComparison.Ordinal)) return item;
            return null;
        }

        /// <summary>Adds the text; returns null when the same text is already in the base.</summary>
        public SnippetItem Add(string text)
        {
            if (FindByText(text) != null) return null;
            SnippetItem item = new SnippetItem();
            item.Id = Guid.NewGuid().ToString("N");
            item.Text = text;
            item.Title = MakeTitle(text);
            item.CreatedUtc = DateTime.UtcNow.ToString("o");
            _items.Add(item);
            return item;
        }

        public bool Delete(string id)
        {
            return _items.RemoveAll(delegate(SnippetItem item) { return item.Id == id; }) > 0;
        }

        public void Save()
        {
            SnippetFile file = new SnippetFile();
            file.Items = _items;
            string temp = FilePath + ".tmp";
            using (FileStream stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                new DataContractJsonSerializer(typeof(SnippetFile)).WriteObject(stream, file);
            }
            try
            {
                if (File.Exists(FilePath)) File.Replace(temp, FilePath, null);
                else File.Move(temp, FilePath);
            }
            catch
            {
                File.Copy(temp, FilePath, true);
                File.Delete(temp);
            }
        }

        /// <summary>The first non-empty line, collapsed and cut.</summary>
        public static string MakeTitle(string text)
        {
            if (text == null) text = "";
            string first = null;
            bool more = false;
            foreach (string rawLine in text.Split(new[] { '\n' }, StringSplitOptions.None))
            {
                string line = CollapseSpaces(rawLine);
                if (line.Length == 0) continue;
                if (first == null) first = line;
                else { more = true; break; }
            }
            if (first == null) return "";
            if (first.Length > TitleLength) return first.Substring(0, TitleLength - 1) + "…";
            return more ? first + "…" : first;
        }

        private static string CollapseSpaces(string line)
        {
            StringBuilder sb = new StringBuilder(line.Length);
            bool space = false;
            foreach (char c in line)
            {
                if (char.IsWhiteSpace(c))
                {
                    if (sb.Length > 0) space = true;
                    continue;
                }
                if (space) { sb.Append(' '); space = false; }
                sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
