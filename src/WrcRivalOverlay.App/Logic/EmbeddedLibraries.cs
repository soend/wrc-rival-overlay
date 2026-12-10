using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security;

namespace WrcRivalOverlay.App.Logic
{
    /// <summary>
    /// The app is one exe, and the DLLs it is built with travel inside it as resources named <c>lib/...</c>. .NET looks
    /// for a DLL beside the exe first and asks here when it finds none. The first such question unpacks every resource
    /// into <c>%LOCALAPPDATA%\WrcRivalOverlay\lib\&lt;build&gt;</c>, laid out as the build's own output folder is, and
    /// the DLLs load from there. WebView2 looks for its native loader under the folder its own DLL came from, so the
    /// loader needs no other help. A build started from its output folder finds its DLLs beside the exe and unpacks
    /// nothing.
    /// This class uses .NET's own types only, because it runs before any other DLL can load.
    /// </summary>
    public sealed class EmbeddedLibraries
    {
        /// <summary>What every embedded DLL's resource name starts with.</summary>
        public const string Prefix = "lib/";

        private static readonly char[] Slash = { '/' };
        private static readonly char[] NotInAName = { '\\', ':', '*', '?', '"', '<', '>', '|' };

        private readonly HashSet<string> _names;
        private readonly Func<string, Stream> _open;
        private readonly Func<string, Assembly> _load;
        private readonly string _root;
        private readonly Dictionary<string, Assembly?> _resolved = new Dictionary<string, Assembly?>(StringComparer.OrdinalIgnoreCase);
        private readonly object _gate = new object();
        private bool _unpacked;

        /// <param name="names">Each file's place under <see cref="Folder"/>, with forward slashes.</param>
        /// <param name="open">Opens one of <paramref name="names"/> for reading.</param>
        /// <param name="root">The folder that holds one folder per build.</param>
        /// <param name="build">This build's own folder name.</param>
        /// <param name="load">Loads a DLL from its path. <see cref="Assembly.LoadFrom(string)"/> if null.</param>
        public EmbeddedLibraries(IEnumerable<string> names, Func<string, Stream> open, string root, string build, Func<string, Assembly>? load = null)
        {
            _names = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            foreach (var name in _names)
            {
                if (!IsPlain(name))
                    throw new ArgumentException("An embedded file's name must stay inside its folder: " + name, nameof(names));
            }
            if (!IsPlain(build) || build.IndexOfAny(Slash) >= 0)
                throw new ArgumentException("A build's folder name must be one plain name: " + build, nameof(build));
            _open = open;
            _load = load ?? Assembly.LoadFrom;
            _root = root;
            Folder = Path.Combine(root, build);
        }

        /// <summary>Reads what <paramref name="exe"/> carries. Each build of the exe gets a folder of its own.</summary>
        public static EmbeddedLibraries From(Assembly exe, string root)
        {
            var names = exe.GetManifestResourceNames()
                .Where(name => name.StartsWith(Prefix, StringComparison.Ordinal))
                .Select(name => name.Substring(Prefix.Length))
                .ToList();
            return new EmbeddedLibraries(
                names,
                name => exe.GetManifestResourceStream(Prefix + name) ?? throw new FileNotFoundException("The exe carries no " + name),
                root,
                exe.ManifestModule.ModuleVersionId.ToString("N"));
        }

        /// <summary>Where this build's DLLs go.</summary>
        public string Folder { get; }

        /// <summary>True once this copy of the app has unpacked its DLLs, so false when they sat beside the exe.</summary>
        public bool Unpacked
        {
            get { lock (_gate) return _unpacked; }
        }

        /// <summary>Why unpacking or loading failed, if it did. The app cannot start after that.</summary>
        public Exception? Failure { get; private set; }

        /// <summary>From here on .NET asks this class for every DLL it does not find itself.</summary>
        public void Attach() => AppDomain.CurrentDomain.AssemblyResolve += (sender, args) => Resolve(args.Name);

        /// <summary>
        /// The DLL .NET asked for by its full name, or null when the exe carries none of that name. Whichever version
        /// was asked for, the answer is the one the exe was built with.
        /// </summary>
        public Assembly? Resolve(string fullName)
        {
            string name;
            try
            {
                name = new AssemblyName(fullName).Name ?? "";
            }
            catch (Exception e) when (e is ArgumentException || e is IOException)
            {
                return null;
            }

            // Only a DLL at the top of the folder is one .NET can ask for. The native loader below it is not. This
            // is settled before the lock: .NET asks for many DLLs the exe does not carry, such as translations of
            // each one, and those questions must never wait behind a load.
            var file = name + ".dll";
            if (name.IndexOfAny(Slash) >= 0 || !_names.Contains(file))
                return null;
            lock (_gate)
            {
                if (_resolved.TryGetValue(name, out var known))
                    return known;
            }

            Assembly? found = null;
            try
            {
                Unpack();
                // Outside the lock. Loading a DLL raises .NET's own events, WPF takes its own locks in them, and a
                // thread holding one of those may be waiting here.
                found = _load(Path.Combine(Folder, file));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is BadImageFormatException
                                      || e is NotSupportedException || e is SecurityException)
            {
                lock (_gate)
                    Failure ??= e;
            }

            lock (_gate)
            {
                // .NET asks again each time something names the DLL, and must get the same one back. Two threads can
                // reach this for one DLL: the same path loads as the same DLL, and the first answer stays.
                if (_resolved.TryGetValue(name, out var first))
                    return first;
                _resolved[name] = found;
                return found;
            }
        }

        /// <summary>
        /// Writes every file that is missing or differs from the exe's copy. A file another copy of the app holds open
        /// is left alone when it already matches.
        /// </summary>
        public void Unpack()
        {
            lock (_gate)
            {
                if (_unpacked)
                    return;
                foreach (var name in _names)
                {
                    var path = Path.Combine(Folder, name.Replace('/', Path.DirectorySeparatorChar));
                    byte[] bytes;
                    using (var stream = _open(name))
                    using (var copy = new MemoryStream())
                    {
                        stream.CopyTo(copy);
                        bytes = copy.ToArray();
                    }
                    if (Holds(path, bytes))
                        continue;

                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    // Written under another name first, so a start that is cut short leaves no half-written DLL.
                    var draft = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        File.WriteAllBytes(draft, bytes);
                        try
                        {
                            // Never deletes what is there first. A second copy of the app starting at the same moment
                            // may have just put the right file in place, and may be about to load it.
                            File.Move(draft, path);
                        }
                        catch (IOException) when (File.Exists(path))
                        {
                            if (Holds(path, bytes))
                                TryDelete(draft);
                            else
                                // A file with other bytes. Swapped in one step, so the name never points at nothing.
                                File.Replace(draft, path, null);
                        }
                    }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                    {
                        TryDelete(draft);
                        if (!Holds(path, bytes))
                            throw;
                    }
                }
                _unpacked = true;
            }
        }

        /// <summary>
        /// Deletes the folders earlier builds unpacked into. Call it only while no other copy of the app can run, since
        /// an older copy still loads DLLs from its folder. Does nothing unless this copy unpacked its own. Never throws.
        /// </summary>
        public void RemoveOtherBuilds()
        {
            if (!Unpacked)
                return;
            try
            {
                foreach (var folder in Directory.GetDirectories(_root))
                {
                    if (string.Equals(Path.GetFullPath(folder), Path.GetFullPath(Folder), StringComparison.OrdinalIgnoreCase))
                        continue;
                    try
                    {
                        Directory.Delete(folder, true);
                    }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                    {
                        // Something holds a file in it. The next start tries again.
                    }
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                // The folders cannot be listed. Nothing is lost by leaving them.
            }
        }

        private static bool Holds(string path, byte[] bytes)
        {
            try
            {
                if (!File.Exists(path))
                    return false;
                // A DLL the app has loaded can still be opened this way.
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (file.Length != bytes.Length)
                        return false;
                    var buffer = new byte[81920];
                    var at = 0;
                    int read;
                    while ((read = file.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        for (var i = 0; i < read; i++)
                        {
                            if (buffer[i] != bytes[at + i])
                                return false;
                        }
                        at += read;
                    }
                    return at == bytes.Length;
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                // Left behind. It is a few megabytes at most, and RemoveOtherBuilds takes it with the folder later.
            }
        }

        // Each part between slashes is an ordinary file or folder name, so the path cannot leave its folder.
        private static bool IsPlain(string name)
        {
            if (name.Length == 0)
                return false;
            foreach (var part in name.Split('/'))
            {
                if (part.Length == 0 || part == "." || part == ".." || part.IndexOfAny(NotInAName) >= 0)
                    return false;
            }
            return true;
        }
    }
}
