using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;

namespace PcTelemetryDeck;

/// <summary>
/// Lee los FPS desde la memoria compartida de RivaTuner (RTSS / MSI Afterburner).
/// Si RTSS no está abierto devuelve "RTSS OFF" sin lanzar excepciones.
/// </summary>
public static class RtssReader
{
    private const uint Signature = 0x52545353; // "RTSS"
    private const int MaxStaleMs = 2000;
    private const int MinEntrySize = 284;      // hasta dwFrameTime (280 + 4)
    private const int MaxEntrySize = 65536;    // RTSS 7.x usa 12416: no rechazarlo
    private const int MaxEntries = 256;

    private static readonly object Gate = new();
    private static RtssSnapshot _cached = new(0, 0, "RTSS OFF");
    private static long _retryAtTicks;

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    public static RtssSnapshot Read()
    {
        // Si RTSS no estaba abierto, no reintentar en cada tic (evita 2 excepciones/s).
        long now = Environment.TickCount64;
        lock (Gate)
        {
            if (now < _retryAtTicks) return _cached;
        }

        var snapshot = ReadCore();

        lock (Gate)
        {
            _cached = snapshot;
            _retryAtTicks = snapshot.ActiveApp == "RTSS OFF" ? Environment.TickCount64 + 3000 : 0;
        }
        return snapshot;
    }

    private static RtssSnapshot ReadCore()
    {
        try
        {
            using var map = MemoryMappedFile.OpenExisting("RTSSSharedMemoryV2", MemoryMappedFileRights.Read);
            using var view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);

            if (view.ReadUInt32(0) != Signature) return new RtssSnapshot(0, 0, "IDLE");

            uint entrySize = view.ReadUInt32(8);
            uint arrayOffset = view.ReadUInt32(12);
            uint arraySize = view.ReadUInt32(16);

            // Validación defensiva: offsets absurdos = versión distinta de RTSS.
            if (entrySize < MinEntrySize || entrySize > MaxEntrySize || arraySize is 0 or > MaxEntries)
                return new RtssSnapshot(0, 0, "IDLE");

            // Los límites se comparan con el tamaño real del mapping: restar 280
            // fuera del bucle descartaba la última entrada válida.
            long capacity = view.Capacity;
            if (arrayOffset < 32 || arrayOffset + 284 > capacity) return new RtssSnapshot(0, 0, "IDLE");

            GetWindowThreadProcessId(GetForegroundWindow(), out uint foregroundPid);
            uint nowTick = unchecked((uint)Environment.TickCount);

            RtssSnapshot? best = null;
            uint bestTick = 0;

            byte[] nameBuffer = new byte[260];

            for (uint i = 0; i < arraySize; i++)
            {
                long offset = arrayOffset + i * entrySize;
                if (offset + 284 > capacity) break;

                uint pid = view.ReadUInt32(offset);
                if (pid == 0) continue;

                uint time0 = view.ReadUInt32(offset + 268);
                uint time1 = view.ReadUInt32(offset + 272);
                uint frames = view.ReadUInt32(offset + 276);
                uint frameTimeUs = view.ReadUInt32(offset + 280);

                if (frames < 2 || time1 <= time0) continue;
                if (unchecked(nowTick - time1) > MaxStaleMs) continue;

                float elapsed = time1 - time0;
                float fps = 1000.0f * frames / elapsed;
                if (!float.IsFinite(fps) || fps <= 0 || fps > 2000) continue;

                // dwFrameTime es el último fotograma, no la media de la ventana:
                // solo se usa si concuerda con los FPS medidos.
                float derived = 1000.0f / fps;
                float reported = frameTimeUs / 1000.0f;
                float frameTime = reported > 0 && MathF.Abs(reported - derived) <= derived * 0.3f
                    ? reported
                    : derived;
                if (!float.IsFinite(frameTime) || frameTime > 5000) continue;

                view.ReadArray(offset + 4, nameBuffer, 0, nameBuffer.Length);
                int end = Array.IndexOf(nameBuffer, (byte)0);
                string path = end > 0 ? Encoding.ASCII.GetString(nameBuffer, 0, end) : string.Empty;
                string exeName = string.IsNullOrWhiteSpace(path) ? "???" : Path.GetFileName(path);

                var candidate = new RtssSnapshot(MathF.Round(fps, 1), MathF.Round(frameTime, 1), exeName);

                // La ventana en primer plano manda; si no, la entrada más reciente.
                if (pid == foregroundPid) return candidate;
                if (best is null || unchecked((uint)(time1 - bestTick)) < 0x80000000u)
                {
                    best = candidate;
                    bestTick = time1;
                }
            }

            return best ?? new RtssSnapshot(0, 0, "IDLE");
        }
        catch (FileNotFoundException)
        {
            return new RtssSnapshot(0, 0, "RTSS OFF");
        }
        catch
        {
            return new RtssSnapshot(0, 0, "RTSS OFF");
        }
    }
}

public record RtssSnapshot(float Fps, float FrameTimeMs, string ActiveApp);
