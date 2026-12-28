using System.Runtime.InteropServices;
using System.Text;

namespace Isola.Services.Voice;

/// <summary>
/// The few calls of ONNX Runtime (Microsoft's, MIT) the voice needs, straight through its C interface: its .NET
/// package would add megabytes to Isola for everyone, and this is only ever used with a voice downloaded. The numbers
/// are the functions' places in its table (OrtApi in onnxruntime_c_api.h), which only ever grows at its end.
/// </summary>
internal sealed unsafe class Onnx : IDisposable
{
    const uint Version = 20;   // any runtime from 1.20 on answers for it
    readonly void** api;
    readonly nint env, options, memory;

    public Onnx(string dll, int threads)
    {
        nint lib = NativeLibrary.Load(dll);
        var root = ((delegate* unmanaged<void**>)NativeLibrary.GetExport(lib, "OrtGetApiBase"))();
        api = ((delegate* unmanaged<uint, void**>)root[0])(Version);
        if (api == null) throw new NotSupportedException("this ONNX Runtime is too old");
        nint e, o, m;
        fixed (byte* name = "isola\0"u8) Check(((delegate* unmanaged<int, byte*, nint*, nint>)api[3])(3 /* errors only */, name, &e));
        env = e;
        Check(((delegate* unmanaged<nint*, nint>)api[10])(&o));
        options = o;
        Check(((delegate* unmanaged<nint, int, nint>)api[24])(o, threads));
        // no memory kept aside for the next run, and no core kept spinning for it: a notification a while from now
        // isn't worth either
        Check(((delegate* unmanaged<nint, nint>)api[19])(o));
        fixed (byte* k = "session.intra_op.allow_spinning\0"u8) fixed (byte* v = "0\0"u8) Check(((delegate* unmanaged<nint, byte*, byte*, nint>)api[130])(o, k, v));
        Check(((delegate* unmanaged<int, int, nint*, nint>)api[69])(0, 0, &m));
        memory = m;
    }

    void Check(nint status)
    {
        if (status == 0) return;
        string why = Marshal.PtrToStringUTF8((nint)((delegate* unmanaged<nint, byte*>)api[2])(status));
        ((delegate* unmanaged<nint, void>)api[93])(status);
        throw new InvalidOperationException(why);
    }

    /// <summary>One language's model, loaded.</summary>
    public nint Open(string file)
    {
        nint s;
        fixed (char* p = file) Check(((delegate* unmanaged<nint, char*, nint, nint*, nint>)api[7])(env, p, options, &s));
        return s;
    }
    public void Close(nint session) => ((delegate* unmanaged<nint, void>)api[95])(session);

    nint Tensor(void* data, nuint bytes, long* shape, nuint dims, int type)
    {
        nint v;
        Check(((delegate* unmanaged<nint, void*, nuint, long*, nuint, int, nint*, nint>)api[49])(memory, data, bytes, shape, dims, type, &v));
        return v;
    }

    T[] Read<T>(nint value) where T : unmanaged
    {
        nint info; nuint n; void* data;
        Check(((delegate* unmanaged<nint, nint*, nint>)api[65])(value, &info));
        try { Check(((delegate* unmanaged<nint, nuint*, nint>)api[64])(info, &n)); }
        finally { ((delegate* unmanaged<nint, void>)api[99])(info); }
        Check(((delegate* unmanaged<nint, void**, nint>)api[51])(value, &data));
        return new ReadOnlySpan<T>(data, (int)n).ToArray();
    }

    /// <summary>Runs the voice: its tokens and style in, the sound (24 kHz) and how long each token took out.</summary>
    public (float[] sound, long[] lengths) Speak(nint session, long[] tokens, float[] style, float speed)
    {
        nint* ins = stackalloc nint[3], outs = stackalloc nint[2];
        ins[0] = ins[1] = ins[2] = outs[0] = outs[1] = 0;
        try
        {
            fixed (long* t = tokens) fixed (float* st = style)
            fixed (byte* a = "input_ids\0"u8) fixed (byte* b = "style\0"u8) fixed (byte* c = "speed\0"u8) fixed (byte* w = "waveform\0"u8) fixed (byte* d = "durations\0"u8)
            {
                long* s1 = stackalloc long[] { 1, tokens.Length }; long* s2 = stackalloc long[] { 1, style.Length }; long* s3 = stackalloc long[] { 1 };
                ins[0] = Tensor(t, (nuint)tokens.Length * 8, s1, 2, 7 /* int64 */);
                ins[1] = Tensor(st, (nuint)style.Length * 4, s2, 2, 1 /* float */);
                ins[2] = Tensor(&speed, 4, s3, 1, 1);
                byte** names = stackalloc byte*[] { a, b, c }; byte** wanted = stackalloc byte*[] { w, d };
                Check(((delegate* unmanaged<nint, nint, byte**, nint*, nuint, byte**, nuint, nint*, nint>)api[9])(session, 0, names, ins, 3, wanted, 2, outs));
                return (Read<float>(outs[0]), Read<long>(outs[1]));
            }
        }
        finally
        {
            var free = (delegate* unmanaged<nint, void>)api[96];
            for (int i = 0; i < 3; i++) if (ins[i] != 0) free(ins[i]);
            for (int i = 0; i < 2; i++) if (outs[i] != 0) free(outs[i]);
        }
    }

    public void Dispose()
    {
        ((delegate* unmanaged<nint, void>)api[94])(memory);
        ((delegate* unmanaged<nint, void>)api[100])(options);
        ((delegate* unmanaged<nint, void>)api[92])(env);
    }
}
