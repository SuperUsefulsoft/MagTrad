using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.ML.OnnxRuntime;

namespace ImageTranslate
{
    /// <summary>Runs the model that fills in drawings, on the graphics card when it can, and otherwise on the processor.</summary>
    public static class GraphicsCard
    {
        static readonly object Gate = new object();
        static IArtFill _shared;
        static bool _failed;

        /// <summary>What it runs on, such as "NVIDIA GeForce RTX 5080", or null before it is used.</summary>
        public static string Device { get; private set; }
        /// <summary>Why the graphics card or the model could not be used, or null.</summary>
        public static string Problem { get; private set; }

        static string Folder => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "model");
        // There while the graphics card is being started. Still there at the next start, it means that this ended the program.
        static string Marker => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ImageTranslate", "graphics-card.trying");

        static string[] Parts() => Directory.Exists(Folder) ? Directory.GetFiles(Folder, "fill.onnx.*").OrderBy(f => f, StringComparer.Ordinal).ToArray() : new string[0];
        public static bool Installed => Parts().Length > 0;

        /// <summary>The model, started at the first call, or null when it cannot be used.</summary>
        public static IArtFill Shared()
        {
            lock (Gate)
            {
                if (_shared != null || _failed || !Installed) return _shared;
                _failed = true;
                try { _shared = Start(); _failed = false; }
                // Missing or damaged files, or a Windows that cannot run it. Text then gets a plain patch, as without the model.
                catch (Exception e) when (!(e is OutOfMemoryException)) { Problem = "The drawing behind text cannot be filled in: " + Plain(e); }
                return _shared;
            }
        }

        /// <summary>Gives the card another chance, such as after a new driver.</summary>
        public static void TryAgain()
        {
            lock (Gate)
            {
                (_shared as IDisposable)?.Dispose(); _shared = null; _failed = false; Problem = null; Device = null;
                Forget();
            }
        }

        static string Plain(Exception e) => (e is TypeInitializationException && e.InnerException != null ? e.InnerException : e).Message.Split('\n')[0].Trim();

        static void Forget()
        {
            try { File.Delete(Marker); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static IArtFill Start()
        {
            var parts = Parts();
            if (parts.Length == 0) throw new FileNotFoundException("the folder \"model\" is missing beside MagTrad.exe.");
            var model = new byte[parts.Sum(p => new FileInfo(p).Length)];
            int at = 0;
            foreach (string part in parts)
            {
                var bytes = File.ReadAllBytes(part);
                Buffer.BlockCopy(bytes, 0, model, at, bytes.Length); at += bytes.Length;
            }
            if (File.Exists(Marker)) Problem = "The graphics card stopped the program last time, so the processor is used instead, which is slower. Open Settings and click Save to try the card again.";
            else
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Marker));
                    File.WriteAllText(Marker, "");
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
                try
                {
                    string name;
                    int card = BestCard(out name);
                    var made = new FillModel(model, card);
                    made.Fill(new float[ArtFill.Size * ArtFill.Size * 3], new bool[ArtFill.Size * ArtFill.Size]); // some cards only fail when they start to work
                    Device = name;
                    return made;
                }
                catch (Exception e) when (!(e is OutOfMemoryException)) { Problem = "The graphics card could not be used, so the processor fills in drawings, which is slower: " + Plain(e); }
                finally { Forget(); }
            }
            var slow = new FillModel(model, -1);
            Device = "the processor";
            return slow;
        }

        // ---- Finding the fastest card, as a laptop can have a slow one too ----

        static int BestCard(out string name)
        {
            name = "the graphics card";
            int best = 0; ulong most = 0;
            try
            {
                var id = typeof(IDXGIFactory1).GUID;
                object made;
                Marshal.ThrowExceptionForHR(CreateDXGIFactory1(ref id, out made));
                var factory = (IDXGIFactory1)made;
                IDXGIAdapter1 adapter;
                for (uint i = 0; factory.EnumAdapters1(i, out adapter) == 0; i++)
                {
                    AdapterDescription about;
                    if (adapter.GetDesc1(out about) == 0 && (about.Flags & 2) == 0 && (ulong)about.DedicatedVideoMemory >= most)
                    {
                        if ((ulong)about.DedicatedVideoMemory == most && most > 0) continue;
                        best = (int)i; most = (ulong)about.DedicatedVideoMemory; name = about.Description;
                    }
                    Marshal.ReleaseComObject(adapter);
                }
                Marshal.ReleaseComObject(factory);
            }
            catch (Exception e) when (e is COMException || e is InvalidCastException || e is DllNotFoundException || e is EntryPointNotFoundException) { }
            return best;
        }

        [DllImport("dxgi.dll")]
        static extern int CreateDXGIFactory1(ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object factory);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct AdapterDescription
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
            public uint VendorId, DeviceId, SubSysId, Revision;
            public UIntPtr DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
            public uint LuidLow; public int LuidHigh;
            public uint Flags;
        }

        // Only the methods with a full signature are called. The others keep the place of theirs.
        [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDXGIFactory1
        {
            void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
            void EnumAdapters(); void MakeWindowAssociation(); void GetWindowAssociation(); void CreateSwapChain(); void CreateSoftwareAdapter();
            [PreserveSig] int EnumAdapters1(uint number, out IDXGIAdapter1 adapter);
        }

        [ComImport, Guid("29038f61-3839-4626-91fd-086879011a05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDXGIAdapter1
        {
            void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
            void EnumOutputs(); void GetDesc(); void CheckInterfaceSupport();
            [PreserveSig] int GetDesc1(out AdapterDescription about);
        }
    }

    /// <summary>The only class that uses ONNX Runtime, so that the program works without its files.</summary>
    sealed class FillModel : IArtFill, IDisposable
    {
        readonly InferenceSession _session;

        public FillModel(byte[] model, int card)
        {
            using (var options = new SessionOptions())
            {
                options.LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR;
                if (card >= 0)
                {
                    options.EnableMemoryPattern = false; // the graphics card needs both of these
                    options.ExecutionMode = ExecutionMode.ORT_SEQUENTIAL;
                    options.AppendExecutionProvider_DML(card);
                }
                _session = new InferenceSession(model, options);
            }
        }

        public float[] Fill(float[] picture, bool[] where)
        {
            lock (_session)
                using (var image = OrtValue.CreateTensorValueFromMemory(picture, new long[] { 1, 3, ArtFill.Size, ArtFill.Size }))
                using (var mask = OrtValue.CreateTensorValueFromMemory(where.Select(w => w ? 1f : 0f).ToArray(), new long[] { 1, 1, ArtFill.Size, ArtFill.Size }))
                using (var run = new RunOptions())
                using (var result = _session.Run(run, new[] { "image", "mask" }, new[] { image, mask }, new[] { "output" }))
                    return result[0].GetTensorDataAsSpan<float>().ToArray();
        }

        public void Dispose() => _session.Dispose();
    }
}
