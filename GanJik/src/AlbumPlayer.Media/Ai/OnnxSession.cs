using System.Runtime.InteropServices;
using System.Text;
using AlbumPlayer.Core;

namespace AlbumPlayer.Media.Ai;

/// <summary>
/// ONNX Runtime through its C interface, the way the old app calls it (no package: onnxruntime.dll sits beside
/// the models). Calls go through plain function pointers, so this works compiled ahead of time too.
/// The numbers are positions in ONNX Runtime's function table (version 17), the same ones the old app uses.
/// One float tensor in; every output the model has comes back as plain floats (<see cref="RunAll"/>).
/// </summary>
public sealed unsafe class OnnxSession : IDisposable {
    const uint ApiVersion = 17;
    readonly nint* api;
    nint env, options, session, memory;

    /// <param name="gpu">Run on the graphics card through DirectML (DirectML.dll beside onnxruntime.dll is loaded by
    /// full path first, since Windows has an older one of its own).</param>
    // A library is loaded once for the life of the program however many sessions are opened (ONNX Runtime is not
    // meant to be unloaded and loaded again, and loading it anew for every session would only pile up references).
    static readonly Dictionary<string, nint> Loaded = new(StringComparer.OrdinalIgnoreCase);

    static nint Library(string path) {
        string full = Path.GetFullPath(path);
        lock (Loaded) {
            if (!Loaded.TryGetValue(full, out nint module)) Loaded[full] = module = NativeLibrary.Load(full);
            return module;
        }
    }

    public OnnxSession(string library, string model, int threads, bool gpu) {
        IoGuard.AssertOffUi();
        nint module = Library(library);
        var getBase = (delegate* unmanaged<nint>)NativeLibrary.GetExport(module, "OrtGetApiBase");
        nint apiBase = getBase();
        var getApi = (delegate* unmanaged<uint, nint>)(*(nint*)apiBase);
        api = (nint*)getApi(ApiVersion);
        if (api == null) throw new InvalidOperationException("onnxruntime.dll is older than the interface this program uses");
        try {
            byte[] id = Encoding.ASCII.GetBytes("GanJik\0");
            fixed (byte* idPointer = id) fixed (nint* envPointer = &env)
                Check(((delegate* unmanaged<int, byte*, nint*, nint>)api[3])(3, idPointer, envPointer));
            // (Microsoft's build tells Windows what it runs, for those who let Windows send such things: this program tells nobody.)
            Check(((delegate* unmanaged<nint, nint>)api[6])(env));
            fixed (nint* optionsPointer = &options) Check(((delegate* unmanaged<nint*, nint>)api[10])(optionsPointer));
            Check(((delegate* unmanaged<nint, int, nint>)api[24])(options, threads));               // threads inside one operation
            if (gpu) {
                // Basic graph optimization only, memory patterns off, one operation at a time: what DirectML needs
                // (with all optimizations an Intel Iris Xe gave wrong pictures in the old app).
                Check(((delegate* unmanaged<nint, int, nint>)api[23])(options, 1));
                Check(((delegate* unmanaged<nint, nint>)api[17])(options));
                Check(((delegate* unmanaged<nint, int, nint>)api[13])(options, 0));
                Library(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(library))!, "DirectML.dll"));
                var append = (delegate* unmanaged<nint, int, nint>)NativeLibrary.GetExport(module, "OrtSessionOptionsAppendExecutionProvider_DML");
                Check(append(options, 0));
            }
            fixed (char* modelPointer = model) fixed (nint* sessionPointer = &session)
                Check(((delegate* unmanaged<nint, char*, nint, nint*, nint>)api[7])(env, modelPointer, options, sessionPointer));
            fixed (nint* memoryPointer = &memory) Check(((delegate* unmanaged<int, int, nint*, nint>)api[69])(1, 0, memoryPointer));
        } catch { Dispose(); throw; }
    }

    void Check(nint status) {
        if (status == 0) return;
        string message = Marshal.PtrToStringUTF8(((delegate* unmanaged<nint, nint>)api[2])(status)) ?? "ONNX Runtime error";
        ((delegate* unmanaged<nint, void>)api[93])(status);
        throw new InvalidOperationException(message);
    }

    /// <summary>Runs the model on one tensor of floats and returns the output's shape and its first value
    /// (null when the output holds no values at all).</summary>
    public (long[] Shape, float? First) Run(string inputName, string outputName, float[] input, long[] shape) {
        IoGuard.AssertOffUi();
        nint tensor = 0, output = 0, info = 0;
        byte[] inName = Encoding.UTF8.GetBytes(inputName + "\0"), outName = Encoding.UTF8.GetBytes(outputName + "\0");
        fixed (float* data = input) fixed (long* dims = shape) fixed (byte* inPointer = inName) fixed (byte* outPointer = outName) {
            try {
                Check(((delegate* unmanaged<nint, void*, nuint, long*, nuint, int, nint*, nint>)api[49])(
                    memory, data, (nuint)(input.Length * sizeof(float)), dims, (nuint)shape.Length, 1, &tensor));
                byte* inNames = inPointer, outNames = outPointer;
                Check(((delegate* unmanaged<nint, nint, byte**, nint*, nuint, byte**, nuint, nint*, nint>)api[9])(
                    session, 0, &inNames, &tensor, 1, &outNames, 1, &output));
                Check(((delegate* unmanaged<nint, nint*, nint>)api[65])(output, &info));
                nuint count;
                Check(((delegate* unmanaged<nint, nuint*, nint>)api[61])(info, &count));
                var outShape = new long[(int)count];
                fixed (long* outDims = outShape) Check(((delegate* unmanaged<nint, long*, nuint, nint>)api[62])(info, outDims, count));
                long total = 1;   // a tensor with no dimensions holds one value
                foreach (long dim in outShape) total *= Math.Max(0, dim);
                if (total == 0) return (outShape, null);   // an empty tensor has no first value to read
                float* values;
                Check(((delegate* unmanaged<nint, float**, nint>)api[51])(output, &values));
                return (outShape, values[0]);
            } finally {
                if (info != 0) ((delegate* unmanaged<nint, void>)api[99])(info);
                if (output != 0) ((delegate* unmanaged<nint, void>)api[96])(output);
                if (tensor != 0) ((delegate* unmanaged<nint, void>)api[96])(tensor);
            }
        }
    }

    /// <summary>Runs the model on one tensor of floats, any shape. Every output of the names given, as flat floats in their order.</summary>
    public float[][] RunAll(string inputName, IReadOnlyList<string> outputNames, float[] input, ReadOnlySpan<long> shape) {
        IoGuard.AssertOffUi();
        int count = outputNames.Count;
        nint tensor = 0;
        var outputs = new nint[count];
        var names = new nint[count + 1];
        try {
            names[count] = Marshal.StringToCoTaskMemUTF8(inputName);
            for (int i = 0; i < count; i++) names[i] = Marshal.StringToCoTaskMemUTF8(outputNames[i]);
            var results = new float[count][];
            fixed (float* data = input) fixed (long* dims = shape) fixed (nint* outs = outputs) fixed (nint* outNames = names) {
                Check(((delegate* unmanaged<nint, void*, nuint, long*, nuint, int, nint*, nint>)api[49])(
                    memory, data, (nuint)(input.Length * sizeof(float)), dims, (nuint)shape.Length, 1, &tensor));
                byte* inName = (byte*)names[count];
                Check(((delegate* unmanaged<nint, nint, byte**, nint*, nuint, byte**, nuint, nint*, nint>)api[9])(
                    session, 0, &inName, &tensor, 1, (byte**)outNames, (nuint)count, outs));
                for (int i = 0; i < count; i++) {
                    nint info = 0;
                    try {
                        Check(((delegate* unmanaged<nint, nint*, nint>)api[65])(outputs[i], &info));
                        nuint rank;
                        Check(((delegate* unmanaged<nint, nuint*, nint>)api[61])(info, &rank));
                        var size = new long[(int)rank];
                        fixed (long* sizes = size) Check(((delegate* unmanaged<nint, long*, nuint, nint>)api[62])(info, sizes, rank));
                        long total = 1;
                        foreach (long one in size) total *= one;
                        if (total <= 0 || total > int.MaxValue / 4) throw new InvalidDataException("output size");
                        float* values;
                        Check(((delegate* unmanaged<nint, float**, nint>)api[51])(outputs[i], &values));
                        results[i] = new ReadOnlySpan<float>(values, (int)total).ToArray();
                    } finally { if (info != 0) ((delegate* unmanaged<nint, void>)api[99])(info); }
                }
            }
            return results;
        } finally {
            foreach (nint output in outputs) if (output != 0) ((delegate* unmanaged<nint, void>)api[96])(output);
            if (tensor != 0) ((delegate* unmanaged<nint, void>)api[96])(tensor);
            foreach (nint name in names) Marshal.FreeCoTaskMem(name);
        }
    }

    /// <summary>Runs the model on multiple float input tensors and returns all requested outputs as flat float arrays.</summary>
    public float[][] RunMulti(
        IReadOnlyList<(string Name, float[] Data, long[] Shape)> inputs,
        IReadOnlyList<string> outputNames) {
        IoGuard.AssertOffUi();
        int inCount = inputs.Count;
        int outCount = outputNames.Count;
        var inTensors = new nint[inCount];
        var outTensors = new nint[outCount];
        var inNames = new nint[inCount];
        var outNames = new nint[outCount];
        var pins = new GCHandle[inCount];
        try {
            for (int i = 0; i < inCount; i++) {
                inNames[i] = Marshal.StringToCoTaskMemUTF8(inputs[i].Name);
                pins[i] = GCHandle.Alloc(inputs[i].Data, GCHandleType.Pinned);
                fixed (long* dims = inputs[i].Shape) {
                    nint created = 0;
                    Check(((delegate* unmanaged<nint, void*, nuint, long*, nuint, int, nint*, nint>)api[49])(
                        memory, (void*)pins[i].AddrOfPinnedObject(), (nuint)(inputs[i].Data.Length * sizeof(float)),
                        dims, (nuint)inputs[i].Shape.Length, 1, &created));
                    inTensors[i] = created;
                }
            }
            for (int i = 0; i < outCount; i++)
                outNames[i] = Marshal.StringToCoTaskMemUTF8(outputNames[i]);

            fixed (nint* pInNames = inNames)
            fixed (nint* pInTensors = inTensors)
            fixed (nint* pOutNames = outNames)
            fixed (nint* pOutTensors = outTensors) {
                Check(((delegate* unmanaged<nint, nint, byte**, nint*, nuint, byte**, nuint, nint*, nint>)api[9])(
                    session, 0, (byte**)pInNames, pInTensors, (nuint)inCount, (byte**)pOutNames, (nuint)outCount, pOutTensors));
            }

            var results = new float[outCount][];
            for (int i = 0; i < outCount; i++) {
                nint info = 0;
                try {
                    Check(((delegate* unmanaged<nint, nint*, nint>)api[65])(outTensors[i], &info));
                    nuint rank;
                    Check(((delegate* unmanaged<nint, nuint*, nint>)api[61])(info, &rank));
                    var size = new long[(int)rank];
                    fixed (long* sizes = size) Check(((delegate* unmanaged<nint, long*, nuint, nint>)api[62])(info, sizes, rank));
                    long total = 1;
                    foreach (long one in size) total *= one;
                    if (total <= 0 || total > int.MaxValue / 4) throw new InvalidDataException("output size");
                    float* values;
                    Check(((delegate* unmanaged<nint, float**, nint>)api[51])(outTensors[i], &values));
                    results[i] = new ReadOnlySpan<float>(values, (int)total).ToArray();
                } finally { if (info != 0) ((delegate* unmanaged<nint, void>)api[99])(info); }
            }
            return results;
        } finally {
            foreach (nint t in outTensors) if (t != 0) ((delegate* unmanaged<nint, void>)api[96])(t);
            foreach (nint t in inTensors) if (t != 0) ((delegate* unmanaged<nint, void>)api[96])(t);
            foreach (var h in pins) if (h.IsAllocated) h.Free();
            foreach (nint n in inNames) if (n != 0) Marshal.FreeCoTaskMem(n);
            foreach (nint n in outNames) if (n != 0) Marshal.FreeCoTaskMem(n);
        }
    }

    public void Dispose() {
        if (api == null) return;
        if (memory != 0) { ((delegate* unmanaged<nint, void>)api[94])(memory); memory = 0; }
        if (session != 0) { ((delegate* unmanaged<nint, void>)api[95])(session); session = 0; }
        if (options != 0) { ((delegate* unmanaged<nint, void>)api[100])(options); options = 0; }
        if (env != 0) { ((delegate* unmanaged<nint, void>)api[92])(env); env = 0; }
    }
}
