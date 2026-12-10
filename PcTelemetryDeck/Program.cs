using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using PcTelemetryDeck;

// ---------------------------------------------------------------------------
//  PC TELEMETRY DECK
//  Servidor HTTP + WebSocket que expone la telemetría del PC a cualquier
//  navegador de la red local (móvil, tablet...).
//
//  Uso:  PcTelemetryDeck.exe [puerto]
//        PCTD_PORT=8090 PcTelemetryDeck.exe
// ---------------------------------------------------------------------------

const int DefaultPort = 8080;
const int BroadcastIntervalMs = 500;

int port = DefaultPort;
if (args.Length > 0 && int.TryParse(args[0], out int argPort) && argPort is > 0 and < 65536)
    port = argPort;
else if (int.TryParse(Environment.GetEnvironmentVariable("PCTD_PORT"), out int envPort) && envPort is > 0 and < 65536)
    port = envPort;

try { Console.OutputEncoding = Encoding.UTF8; } catch { /* sin consola real */ }
Console.Title = "PC Telemetry Deck";

// Icono propio en la barra de tareas / menú inicio.
try { AppIdentity.Set("PcTelemetryDeck.HUD"); } catch { }

// Instancia única por puerto: evita el clásico "puerto en uso".
using var singleInstance = new Mutex(true, $@"Local\PcTelemetryDeck_{port}", out bool isFirstInstance);
if (!isFirstInstance)
{
    Write("Ya hay una instancia en marcha con ese puerto.", ConsoleColor.Yellow);
    PrintAddresses(port);
    return;
}

PrintBanner();
EnsureFirewallRule(port);
PrintNetworkHint();

HardwareReader? hardware = null;
try
{
    hardware = new HardwareReader();
    Write("Sensores: OK", ConsoleColor.DarkGray);
}
catch (Exception ex)
{
    Write("Aviso: no se pudo abrir LibreHardwareMonitor.", ConsoleColor.Yellow);
    Write("  " + ex.Message, ConsoleColor.DarkGray);
    Write("  El panel mostrará -- en CPU / GPU / RAM.", ConsoleColor.DarkGray);
}

var clients = new ConcurrentDictionary<Guid, WebSocket>();
var listener = new HttpListener();
listener.Prefixes.Add($"http://+:{port}/");

try
{
    listener.Start();
}
catch (HttpListenerException ex) when (ex.ErrorCode == 5)
{
    Write($"Permiso denegado al abrir el puerto {port}.", ConsoleColor.Red);
    Write("Este programa necesita ejecutarse como administrador.", ConsoleColor.DarkGray);
    return;
}
catch (Exception ex)
{
    Write($"No se pudo abrir el puerto {port}: {ex.Message}", ConsoleColor.Red);
    Write($"Prueba otro puerto:  PcTelemetryDeck.exe {port + 1}", ConsoleColor.DarkGray);
    return;
}

PrintAddresses(port);
Console.WriteLine();
Write("Ctrl+C para detener. Cierra esta ventana para apagar el panel.", ConsoleColor.DarkGray);

_ = Task.Run(BroadcastLoopAsync);

while (listener.IsListening)
{
    HttpListenerContext context;
    try
    {
        context = await listener.GetContextAsync();
    }
    catch (Exception ex)
    {
        // Nunca dejar de escuchar por un fallo puntual.
        Console.WriteLine("Aviso: " + ex.Message);
        await Task.Delay(1000);
        continue;
    }

    _ = Task.Run(() => HandleRequestAsync(context));
}

// ---------------------------------------------------------------------------
//  Bucle de telemetría: si algo falla se registra y se continúa.
// ---------------------------------------------------------------------------
async Task BroadcastLoopAsync()
{
    var jsonOptions = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    var stopwatch = new Stopwatch();
    int consecutiveErrors = 0;

    while (true)
    {
        stopwatch.Restart();
        try
        {
            if (!clients.IsEmpty)
            {
                var hwSnap = hardware is not null ? hardware.Read() : HardwareSnapshot.Empty;
                var payload = new TelemetryPayload(
                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    hwSnap,
                    RtssReader.Read());

                byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(payload, jsonOptions);

                foreach (var (id, socket) in clients)
                {
                    if (socket.State != WebSocketState.Open)
                    {
                        DropClient(id, socket);
                        continue;
                    }

                    // Un móvil dormido no debe bloquear al resto.
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    try
                    {
                        await socket.SendAsync(bytes, WebSocketMessageType.Text, true, timeout.Token);
                    }
                    catch
                    {
                        DropClient(id, socket);
                    }
                }
            }
            consecutiveErrors = 0;
        }
        catch (Exception ex)
        {
            if (consecutiveErrors++ == 0)
                Console.WriteLine("Error leyendo telemetría: " + ex.Message);
        }

        int wait = BroadcastIntervalMs - (int)stopwatch.ElapsedMilliseconds;
        await Task.Delay(Math.Clamp(wait, 100, BroadcastIntervalMs));
    }
}

void DropClient(Guid id, WebSocket socket)
{
    clients.TryRemove(id, out _);
    try { socket.Abort(); } catch { }
}

async Task HandleRequestAsync(HttpListenerContext context)
{
    try
    {
        string path = context.Request.Url?.AbsolutePath ?? "/";

        if (context.Request.IsWebSocketRequest && path.Equals("/ws", StringComparison.OrdinalIgnoreCase))
        {
            await HandleWebSocketAsync(context);
            return;
        }

        await ServeAssetAsync(context, path);
    }
    catch
    {
        try { context.Response.Abort(); } catch { }
    }
}

async Task HandleWebSocketAsync(HttpListenerContext context)
{
    HttpListenerWebSocketContext wsContext;
    try
    {
        wsContext = await context.AcceptWebSocketAsync(null);
    }
    catch (Exception ex)
    {
        Console.WriteLine("No se pudo aceptar WebSocket: " + ex.Message);
        try { context.Response.Abort(); } catch { }
        return;
    }

    var socket = wsContext.WebSocket;
    var id = Guid.NewGuid();
    clients[id] = socket;
    Write($"Móvil conectado ({clients.Count} en total).", ConsoleColor.DarkGray);

    var buffer = new byte[1024];
    try
    {
        while (socket.State == WebSocketState.Open)
        {
            var result = await socket.ReceiveAsync(buffer, CancellationToken.None);
            if (result.MessageType == WebSocketMessageType.Close) break;
        }
    }
    catch { /* desconexión brusca del móvil */ }
    finally
    {
        clients.TryRemove(id, out _);
        try
        {
            if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
        }
        catch { }
        try { socket.Dispose(); } catch { }
        Write($"Móvil desconectado ({clients.Count} restantes).", ConsoleColor.DarkGray);
    }
}

async Task ServeAssetAsync(HttpListenerContext context, string urlPath)
{
    string relative = urlPath.Replace('\\', '/').TrimStart('/');
    if (relative.Length == 0) relative = "index.html";
    if (relative.EndsWith('/')) relative += "index.html";

    // Sin salir de wwwroot ni permitir unidades/UNC.
    if (relative.Contains("..") || relative.Contains(':') || relative.StartsWith('.'))
    {
        context.Response.StatusCode = 404;
        context.Response.Close();
        return;
    }

    byte[]? content = LoadAsset(relative);
    if (content is null)
    {
        context.Response.StatusCode = 404;
        context.Response.Close();
        return;
    }

    var response = context.Response;
    response.StatusCode = 200;
    response.ContentType = ContentTypeFor(relative);
    response.Headers["X-Content-Type-Options"] = "nosniff";
    response.Headers["Cache-Control"] =
        relative.EndsWith(".html", StringComparison.OrdinalIgnoreCase) ||
        relative.EndsWith(".js", StringComparison.OrdinalIgnoreCase)
            ? "no-cache"
            : "public, max-age=3600";
    response.ContentLength64 = content.Length;

    if (!context.Request.HttpMethod.Equals("HEAD", StringComparison.OrdinalIgnoreCase))
        await response.OutputStream.WriteAsync(content);

    response.Close();
}

// ---------------------------------------------------------------------------
//  Utilidades
// ---------------------------------------------------------------------------

// Sirve desde la carpeta wwwroot si existe (así se puede editar el HUD sin
// recompilar) y, si no, desde los recursos incrustados en el .exe.
static byte[]? LoadAsset(string relative)
{
    try
    {
        string onDisk = Path.Combine(AppContext.BaseDirectory, "wwwroot", relative);
        if (File.Exists(onDisk)) return File.ReadAllBytes(onDisk);
    }
    catch { }

    string resource = "PcTelemetryDeck.wwwroot." + relative.Replace('/', '.').Replace('\\', '.');
    try
    {
        using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource);
        if (stream is null) return null;
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }
    catch { return null; }
}

static string ContentTypeFor(string path) => Path.GetExtension(path).ToLowerInvariant() switch
{
    ".html" => "text/html; charset=utf-8",
    ".json" => "application/json; charset=utf-8",
    ".webmanifest" => "application/manifest+json; charset=utf-8",
    ".js" => "application/javascript; charset=utf-8",
    ".css" => "text/css; charset=utf-8",
    ".svg" => "image/svg+xml",
    ".png" => "image/png",
    ".ico" => "image/x-icon",
    ".txt" => "text/plain; charset=utf-8",
    _ => "application/octet-stream"
};

static void PrintBanner()
{
    Console.ForegroundColor = ConsoleColor.Cyan;
    Console.WriteLine();
    Console.WriteLine("  ============================================");
    Console.WriteLine("     PC TELEMETRY DECK");
    Console.WriteLine("  ============================================");
    Console.ResetColor();
}

static void PrintAddresses(int port)
{
    Console.WriteLine();
    Console.ForegroundColor = ConsoleColor.Green;
    Console.WriteLine("  Abre esto en el navegador del móvil:");
    Console.ResetColor();

    var ips = GetLocalIPv4s().ToList();
    if (ips.Count == 0)
    {
        Console.WriteLine("  (sin red local detectada)");
        return;
    }

    foreach (var (ip, adapter) in ips)
    {
        Console.ForegroundColor = ConsoleColor.White;
        Console.WriteLine($"     http://{ip}:{port}/");
        Console.ResetColor();
        Console.ForegroundColor = ConsoleColor.DarkGray;
        Console.WriteLine($"       ({adapter})");
        Console.ResetColor();
    }
}

static void Write(string message, ConsoleColor color)
{
    Console.ForegroundColor = color;
    Console.WriteLine("  " + message);
    Console.ResetColor();
}

static IEnumerable<(string Ip, string Adapter)> GetLocalIPv4s()
{
    List<(string, string)> addresses;
    try
    {
        addresses = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                        n.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                        n.NetworkInterfaceType != NetworkInterfaceType.Tunnel &&
                        !IsVirtualAdapter(n))
            .SelectMany(n => n.GetIPProperties().UnicastAddresses
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address))
                .Select(a => (a.Address.ToString(), n.Name)))
            .Distinct()
            .ToList();
    }
    catch
    {
        return Array.Empty<(string, string)>();
    }
    return addresses;
}

// Evita ofrecer IPs de adaptadores virtuales (Hyper-V, VMware, WSL, VPN...),
// que el móvil no puede alcanzar.
static bool IsVirtualAdapter(NetworkInterface nic)
{
    string haystack = nic.Name + " " + nic.Description;
    string[] markers =
    {
        "vEthernet", "Hyper-V", "VMware", "VirtualBox", "Virtual", "Loopback",
        "TAP-", "WSL", "Tailscale", "ZeroTier", "WireGuard", "OpenVPN", "Bluetooth"
    };

    foreach (string marker in markers)
        if (haystack.Contains(marker, StringComparison.OrdinalIgnoreCase)) return true;

    return false;
}

// Crea/actualiza una regla de firewall para el puerto. Se aplica a todos los
// perfiles porque Windows clasifica muchas redes domesticas como "Publica" y
// entonces una regla solo-private no deja entrar al movil.
static void EnsureFirewallRule(int port)
{
    string ruleName = $"PC Telemetry Deck ({port})";
    try
    {
        bool exists = RunNetsh($"advfirewall firewall show rule name=\"{ruleName}\"")
            .Contains(ruleName, StringComparison.OrdinalIgnoreCase);

        if (!exists)
        {
            RunNetsh($"advfirewall firewall add rule name=\"{ruleName}\" dir=in action=allow protocol=TCP localport={port} profile=any enable=yes");
            Write($"Firewall: puerto {port} abierto para todos los perfiles.", ConsoleColor.DarkGray);
        }
        else
        {
            // Arregla instalaciones anteriores que solo abrian redes privadas.
            RunNetsh($"advfirewall firewall set rule name=\"{ruleName}\" new profile=any enable=yes");
            Write($"Firewall: regla del puerto {port} actualizada (todos los perfiles).", ConsoleColor.DarkGray);
        }
    }
    catch
    {
        Write($"Firewall: no se pudo abrir el puerto {port} automaticamente.", ConsoleColor.DarkYellow);
        Write("  Ejecuta esto en una consola como administrador:", ConsoleColor.DarkGray);
        Write($"  netsh advfirewall firewall add rule name=\"{ruleName}\" dir=in action=allow protocol=TCP localport={port} profile=any", ConsoleColor.Gray);
    }
}

// Avisa si la red esta clasificada como Publica (causa habitual de que el movil
// no conecte aunque el programa funcione en localhost).
static void PrintNetworkHint()
{
    try
    {
        var startInfo = new ProcessStartInfo(
            "powershell",
            "-NoProfile -NonInteractive -Command \"(Get-NetConnectionProfile | Select-Object -ExpandProperty NetworkCategory -Unique) -join ','\"")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(startInfo);
        if (process is null) return;

        string category = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit(4000);

        if (category.Contains("Public", StringComparison.OrdinalIgnoreCase))
        {
            Write("Red clasificada como Publica por Windows.", ConsoleColor.DarkYellow);
            Write("  El puerto se abre igualmente, pero algunos routers con", ConsoleColor.DarkGray);
            Write("  'aislamiento de clientes' impiden que el movil lo alcance.", ConsoleColor.DarkGray);
        }
    }
    catch
    {
        // Solo es informativo.
    }
}

static string RunNetsh(string arguments)
{
    var startInfo = new ProcessStartInfo("netsh", arguments)
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
        CreateNoWindow = true
    };

    using var process = Process.Start(startInfo);
    if (process is null) return string.Empty;

    string output = process.StandardOutput.ReadToEnd();
    process.WaitForExit(4000);
    return output;
}

// ---------------------------------------------------------------------------
//  Tipos auxiliares
// ---------------------------------------------------------------------------

public record TelemetryPayload(long T, HardwareSnapshot Hw, RtssSnapshot Rtss);

static class AppIdentity
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    public static void Set(string appId) => SetCurrentProcessExplicitAppUserModelID(appId);
}
