# PC Telemetry Deck

Panel de telemetría del PC en el navegador del móvil: CPU, GPU, RAM, red y FPS en
tiempo real. El propio `.exe` sirve la página por la red local y envía los datos
por WebSocket cada 500 ms. No usa nube, no necesita cuenta y no instala nada en
el móvil.

![icono](wwwroot/icon-512.png)

- **Un solo ejecutable** autocontenido (Windows x64, sin instalar .NET).
- **Sin dependencias externas en tiempo de ejecución** salvo los drivers de tu PC.
- **Consumo medido**: ~0.1 % de CPU y ~113 MB de RAM (ver [Consumo](#consumo)).
- **Instalable como app** en iPhone, iPad, Android y Samsung.

---

## Índice

1. [Qué hace](#qué-hace)
2. [Qué NO hace](#qué-no-hace)
3. [Cómo funciona](#cómo-funciona)
4. [Dependencias](#dependencias)
5. [Requisitos](#requisitos)
6. [Uso](#uso)
7. [Ajustes desde el móvil](#ajustes-desde-el-móvil)
8. [FPS (RTSS)](#fps-rtss)
9. [Consumo](#consumo)
10. [Compilar](#compilar)
11. [Estructura del proyecto](#estructura-del-proyecto)
12. [Seguridad](#seguridad)
13. [Problemas frecuentes](#problemas-frecuentes)

---

## Qué hace

Muestra en el móvil, en tarjetas grandes y legibles a distancia, lo que está
haciendo tu PC:

| Tarjeta | Datos |
| --- | --- |
| **CPU** | Uso total (%), temperatura y frecuencia |
| **GPU** | Uso (%), temperatura y VRAM usada / total |
| **FPS** | FPS del juego en primer plano, tiempo de fotograma y proceso (RTSS) |
| **RAM** | Usada / total en GB, porcentaje de uso y velocidad en MHz |
| **RED** | Descarga y subida en KB/s, sumando las interfaces físicas |

Además:

- **Servidor local**: abre un `HttpListener` en el puerto 8080 y sirve el HUD a
  cualquier navegador de la misma Wi-Fi.
- **Actualización en vivo** por WebSocket, sin recargar la página.
- **Diseño móvil**: 2 columnas en vertical, 3 en horizontal con la gráfica de
  FPS más alta.
- **Ajustes por dispositivo**: muestra u oculta tarjetas (se guarda en ese móvil).
- **Pantalla completa** y **pantalla encendida** (cuando el navegador lo permite).
- **Regla de firewall automática** para el puerto en todos los perfiles.
- **Instancia única** por puerto y mensajes claros si el puerto está ocupado.
- **Tolerante a fallos**: si un sensor falla, el panel sigue vivo y muestra `--`.

## Qué NO hace

Es importante saber dónde termina:

- **No controla el PC.** Solo lee y muestra. No cambia ventiladores, voltajes,
  overclock ni nada.
- **No funciona fuera de tu red local.** No hay retransmisión por Internet, ni
  cuenta, ni servidor remoto.
- **No guarda historial.** La gráfica de FPS vive en la memoria del móvil; al
  recargar se pierde. No hay base de datos ni registro en disco.
- **No requiere RTSS para lo demás.** Sin RTSS solo se pierden los FPS.
- **No mide temperatura de la RAM.** La mayoría de módulos de escritorio no
  tienen sensor, así que ese hueco lo ocupa la **velocidad** (MHz).
- **No inventa datos.** Si un sensor no existe (portátiles, drivers antiguos),
  muestra `--`; no rellena con valores falsos.
- **No se instala como servicio.** Se ejecuta cuando lo abres, y al cerrar la
  ventana se apaga el panel.
- **No usa HTTPS.** La PWA en Android necesita un flag de Chrome o un túnel con
  certificado (ver [Instalar en el móvil](#instalar-en-el-móvil-como-app)).

## Cómo funciona

```
┌──────────────────── PC ─────────────────────┐        ┌──── Móvil ────┐
│                                             │        │               │
│  HardwareReader ─┐                          │        │   index.html  │
│  (LHM + SMBIOS)  │                          │        │   (HUD + PWA) │
│                  ├─► BroadcastLoop (500 ms) │  WS    │               │
│  RtssReader ─────┘        │                 │◄──────►│  WebSocket    │
│                           ▼                 │        │               │
│                    JSON → HttpListener :8080│        └───────────────┘
│                           │                 │
│                     wwwroot (disco o       │
│                     incrustado en el .exe)  │
└─────────────────────────────────────────────┘
```

1. **Arranque.** Lee el puerto (argumento o `PCTD_PORT`), comprueba que no haya
   otra instancia con un mutex, abre LibreHardwareMonitor y crea la regla de
   firewall.
2. **Servidor.** `HttpListener` escucha en `http://+:8080/`. Cada petición se
   atiende en su propia tarea: los archivos del HUD, o el WebSocket en `/ws`.
3. **Lectura de sensores.** Cada 500 ms, si hay algún móvil conectado:
   - **CPU/GPU/RED**: LibreHardwareMonitor. Se busca el sensor por nombre
     (`CPU Total`, `GPU Core`…) y, si no aparece, se usa el máximo de ese tipo
     para aguantar cambios entre versiones.
   - **RAM**: `GlobalMemoryStatusEx` de Windows, para que el número coincida con
     el Administrador de tareas. La velocidad sale de la tabla SMBIOS tipo 17
     (`GetSystemFirmwareTable('RSMB')`), leída una sola vez y cacheada.
   - **FPS**: memoria compartida `RTSSSharedMemoryV2`. Se prefiere la entrada del
     proceso en primer plano; si no hay, la más reciente. Sin RTSS abierto no se
     reintenta en cada tic (espera 3 s) para no gastar CPU en excepciones.
4. **Envío.** El snapshot se serializa a JSON (`camelCase`) y se manda a todos los
   clientes. Un móvil dormido tiene 2 s de timeout y se descarta, así no bloquea
   al resto.
5. **Entrega del HUD.** Primero busca `wwwroot` junto al `.exe` (así puedes editar
   el diseño sin recompilar); si no existe, lo saca de los recursos incrustados
   dentro del ejecutable.
6. **Sin conexión.** El móvil reintenta el WebSocket automáticamente y el HUD
   enseña el estado en la píldora de conexión.

La memoria virtual también se lee y viaja en el JSON, pero la web ya no la
muestra como tarjeta.

## Dependencias

### En ejecución

| Dependencia | Necesaria | Para qué |
| --- | --- | --- |
| Windows 10/11 x64 | Sí | Plataforma (usa `HttpListener`, WMI y APIs Win32) |
| .NET 8 | No | Va incrustado: el `.exe` es autocontenido |
| Permisos de administrador | Sí | Leer temperaturas y abrir el puerto |
| LibreHardwareMonitorLib 0.9.6 | No (va incluida) | Sensores de CPU, GPU y red |
| RTSS o MSI Afterburner | No (opcional) | Solo los FPS del juego |
| Red local Wi-Fi | Sí | El móvil tiene que alcanzar el PC |

**No hay** base de datos, servidor web externo, servicio en la nube, cuenta ni
telemetría propia: el programa no manda nada fuera de tu red.

### Para compilar

- .NET SDK 8.
- NuGet `LibreHardwareMonitorLib` 0.9.6 (se restaura solo).
- PowerShell (para `Instalar.ps1` y el generador de iconos).

## Requisitos

- Windows 10/11 x64.
- Permisos de administrador (el manifiesto lo pide al abrir).
- Puerto 8080 libre (o el que elijas).
- Opcional: RTSS / MSI Afterburner abierto para ver FPS.

## Uso

1. Abre `PcTelemetryDeck.exe` y acepta el aviso de administrador.
2. La ventana muestra la dirección, por ejemplo:

   ```
   Abre esto en el navegador del móvil:
      http://192.168.1.50:8080/
   ```

3. Escribe esa dirección en el navegador del móvil (misma red Wi-Fi).
4. En el móvil, pulsa **⚙** para elegir qué tarjetas quieres ver.

La primera vez Windows puede preguntar por el firewall: el programa ya intenta
crear la regla. Si el móvil no conecta, mira [Problemas frecuentes](#problemas-frecuentes).

### Instalar en el móvil (como app)

Queda un icono en la pantalla de inicio y se abre a pantalla completa.

**iPhone / iPad (Safari)** — funciona siempre, sin tocar nada:

1. Abre el panel en Safari.
2. Toca **Compartir** (el cuadro con la flecha).
3. Elige **Añadir a pantalla de inicio**.

**Android (Chrome)** — Chrome solo deja instalar desde `https://` o `localhost`,
y el panel se sirve por `http://`. Marca la dirección como segura una vez:

1. Abre `chrome://flags/#unsafely-treat-insecure-origin-as-secure`.
2. Escribe la dirección del panel con su puerto, por ejemplo
   `http://192.168.1.50:8080`.
3. Pon el flag en **Enabled** y pulsa **Relaunch**.
4. Entra otra vez y toca la píldora **CONECTADO** → **⤓ INSTALAR APP**.

El mismo botón está en el menú de Chrome: **⋮ → Instalar aplicación** (o
**Añadir a pantalla de inicio**).

**Samsung Internet**: menú → **Añadir página a** → **Pantalla de inicio**.

Si más adelante quieres instalarlo sin tocar flags, hay que servir el panel por
HTTPS con un certificado válido (por ejemplo un túnel de Cloudflare).

### Anclar a la barra de tareas

```powershell
powershell -ExecutionPolicy Bypass -File Instalar.ps1
```

Copia el programa a `%LOCALAPPDATA%\Programs\PcTelemetryDeck`, crea accesos en el
menú Inicio y el escritorio, e intenta anclarlo. Windows 11 no siempre permite el
anclaje automático; si no aparece:

1. Inicio → escribe `PC Telemetry Deck`.
2. Clic derecho → **Mostrar más opciones** → **Anclar a la barra de tareas**.

## Ajustes desde el móvil

- **Píldora de conexión** (arriba a la derecha, `CONECTADO`): muestra el servidor,
  el estado del enlace y la hora de la última lectura. Tiene los botones
  **⚙ CONFIG**, **⛶ PANTALLA** e **⤓ INSTALAR APP**.
- **⚙ CONFIG**: muestra u oculta CPU, GPU, FPS, RAM y RED. Se guarda en el
  `localStorage` de ese móvil, así que cada dispositivo tiene la suya. También se
  abre con triple toque en la esquina superior izquierda.
- **⛶ PANTALLA**: pantalla completa.
- **AWAKE**: evita que se apague la pantalla. El navegador solo lo permite en
  **HTTPS o localhost**; por `http://192.168…` aparece como `AWAKE ✕`.

En vertical el panel usa dos columnas: CPU y GPU arriba, la gráfica de FPS a ancho
completo y RAM junto a RED debajo. Girado usa tres columnas y la tarjeta de FPS
ocupa las dos filas de la derecha.

## FPS (RTSS)

Se leen de la memoria compartida de RivaTuner:

- RTSS (o MSI Afterburner) debe estar abierto.
- El juego debe estar en pantalla completa o ventana sin bordes con el OSD activo.
- Sin juego activo se muestra `IDLE`; sin RTSS abierto, `RTSS OFF`.

## Consumo

Medición real del `.exe` en un PC de 12 núcleos, con 120 muestras cada 5 s
durante **10 minutos** (10/12/2026):

| Métrica | Valor |
| --- | --- |
| CPU media (del PC completo) | **0.10 %** (máx. 0.23 %, mín. 0.03 %) |
| CPU acumulada | 14.8 s desde que arrancó |
| RAM (working set) | **113 MB** (112.3 – 113.9 MB, estable) |
| RAM privada | 58 MB |
| Hilos / handles | 10 – 13 / 377 – 389 |
| CPU del sistema durante la prueba | 23 % (el resto, de otras apps) |

En 10 minutos no subió la memoria ni se disparó la CPU: no hay fuga visible. Para
tu uso normal (ver el móvil mientras trabajas) el impacto es despreciable.

## Compilar

```powershell
# exe unico y autonomo en dist\PcTelemetryDeck.exe
dotnet publish -c Release

# solo compilar
dotnet build -c Release
```

El icono se regenera con:

```powershell
powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1
```

## Opciones

| Opción | Descripción |
| --- | --- |
| `PcTelemetryDeck.exe 8090` | Usa otro puerto. |
| `PCTD_PORT=8090` | Lo mismo, por variable de entorno. |

El intervalo de refresco está fijado en 500 ms en `Program.cs`
(`BroadcastIntervalMs`).

## Estructura del proyecto

```
PcTelemetryDeck/
├── Program.cs            servidor HTTP + WebSocket + firewall + utilidades
├── HardwareReader.cs     CPU/GPU/RAM/red (LibreHardwareMonitor + SMBIOS)
├── RtssReader.cs         FPS desde la memoria compartida de RTSS
├── app.manifest          requiere administrador
├── icon.ico              icono del .exe
├── Instalar.ps1          instalación + accesos directos
├── Arreglar-Firewall.cmd abre el puerto a mano si Windows lo bloquea
├── tools/make-icon.ps1   genera iconos
└── wwwroot/
    ├── index.html        HUD (responsive, ajustes, gráfica)
    ├── manifest.json     PWA
    ├── sw.js             service worker (caché pctd-v4)
    ├── icon-192.png
    ├── icon-512.png
    └── favicon.png
```

## Seguridad

El panel no tiene contraseña y escucha en todas las interfaces: cualquiera en tu
red local puede verlo. Es para uso doméstico; no lo expongas a Internet sin poner
algo delante (VPN, proxy con autenticación o HTTPS).

## Problemas frecuentes

**El móvil no conecta**

- Comprueba que está en la misma red Wi-Fi (no en datos móviles).
- En el PC abre `http://localhost:8080/`: si ahí funciona, es firewall.
- Firewall de Windows → Permitir una aplicación → `PcTelemetryDeck`, o ejecuta
  `Arreglar-Firewall.cmd` como administrador.
- Si el router tiene "aislamiento de clientes" (AP isolation), desactívalo.

**Sale `--` en CPU/GPU/RAM**

- Ejecuta como administrador.
- Algunos portátiles o drivers no exponen ciertos sensores; el resto sigue
  funcionando.

**La velocidad de la RAM sale `--`**

- Algunos equipos no publican la tabla SMBIOS o la dan en blanco. No afecta al
  resto de la tarjeta.

**Sale `500` o "no se pudo abrir el puerto"**

- Otro programa usa el 8080. Arranca con otro puerto: `PcTelemetryDeck.exe 8090`.
- Si ya hay una instancia, el programa lo detecta y no abre una segunda.

**FPS en `RTSS OFF`**

- Abre RTSS/Afterburner. Se reintenta cada 3 segundos automáticamente.

**Cambié el HUD y el móvil sigue igual**

- El service worker cachea los archivos. Cierra y abre la app del móvil, o
  recarga con el botón de recarga. Al publicar una versión nueva, sube el número
  de `CACHE` en `wwwroot/sw.js`.
