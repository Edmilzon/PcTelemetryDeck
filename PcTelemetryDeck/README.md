# PC Telemetry Deck

Panel de telemetría del PC que se abre en el navegador del móvil: CPU, GPU, RAM,
red y FPS en tiempo real. No necesita nube: el propio `.exe` sirve la página por
la red local y envía los datos por WebSocket cada 500 ms.

![icono](wwwroot/icon-512.png)

## Qué incluye

- **Un solo `.exe`**: el HUD va dentro del ejecutable, así que se puede mover o
  anclar sin depender de otras carpetas (aunque también acepta `wwwroot` en disco
  para editar el diseño sin recompilar).
- **Robusto**: si un sensor falla, el panel sigue vivo y muestra `--`; reconexión
  automática del móvil; un móvil colgado no bloquea al resto.
- **Regla de firewall automática** para el puerto 8080 en redes privadas.
- **Instancia única** y detección de puerto ocupado con mensajes claros.
- **Ajustable desde el móvil**: botón ⚙ para elegir qué tarjetas se ven
  (se guarda en ese móvil), pantalla completa y modo "pantalla encendida".

## Requisitos

- Windows 10/11 x64.
- Permisos de administrador (para leer temperaturas y abrir el puerto).
- Opcional: **RTSS / MSI Afterburner** abierto para ver los FPS del juego.
- Para compilar: .NET SDK 8.

## Uso

1. Abre `PcTelemetryDeck.exe` (acepta el aviso de administrador).
2. La ventana muestra la dirección, por ejemplo:

   ```
   Abre esto en el navegador del móvil:
      http://192.168.1.50:8080/
   ```

3. Escribe esa dirección en el navegador del móvil (misma red Wi-Fi).
4. En el móvil, pulsa **⚙** para elegir qué tarjetas quieres ver.

La primera vez Windows puede preguntar por el firewall: el programa ya intenta
crear la regla. Si el móvil no conecta, revisa la sección de problemas.

### Instalar en el móvil (como app)

El panel se puede instalar como app: queda un icono en la pantalla de inicio y se
abre a pantalla completa, sin la barra del navegador.

**iPhone / iPad (Safari):** funciona siempre, sin tocar nada.

1. Abre el panel en Safari.
2. Toca **Compartir** (el cuadro con la flecha).
3. Elige **Añadir a pantalla de inicio**.

**Android (Chrome):** Chrome solo deja instalar desde `https://` o `localhost`, y
el panel se sirve por `http://`. Para que aparezca la opción hay que marcar esta
dirección como segura una vez:

1. En Chrome abre `chrome://flags/#unsafely-treat-insecure-origin-as-secure`.
2. Escribe la dirección del panel con su puerto, por ejemplo
   `http://192.168.1.50:8080`.
3. Pon el flag en **Enabled** y pulsa **Relaunch**.
4. Entra otra vez en el panel y toca la píldora **CONECTADO** → **⤓ INSTALAR APP**.

El mismo botón está en el menú de Chrome: **⋮ → Instalar aplicación** (o
**Añadir a pantalla de inicio** si no aparece la primera).

Con **Samsung Internet** en un Samsung: menú → **Añadir página a** → **Pantalla de
inicio**.

Si más adelante quieres instalarlo sin tocar flags, hay que servir el panel por
HTTPS con un certificado válido (por ejemplo un túnel de Cloudflare o similares).

### Anclar a la barra de tareas

Ejecuta una vez:

```powershell
powershell -ExecutionPolicy Bypass -File Instalar.ps1
```

Copia el programa a `%LOCALAPPDATA%\Programs\PcTelemetryDeck`, crea accesos en el
menú Inicio y el escritorio, e intenta anclarlo. Windows 11 no siempre permite el
anclaje automático, así que si no aparece:

1. Inicio → escribe `PC Telemetry Deck`.
2. Clic derecho → **Mostrar más opciones** → **Anclar a la barra de tareas**.
3. También puedes arrastrar el acceso del escritorio a la barra.

Al abrirlo pedirá administrador otra vez: es necesario para los sensores.

## Ajustes desde el móvil

- **Píldora de conexión** (arriba a la derecha, `CONECTADO`): al tocarla se abre
  un menú con el servidor, el estado del enlace, la hora de la última lectura y
  dos botones: **⚙ CONFIG** y **⛶ PANTALLA**.
- **⚙ CONFIG**: muestra u oculta CPU, GPU, FPS, RAM y RED. La
  selección queda guardada en `localStorage` de ese móvil, así que cada
  dispositivo puede tener la suya. También se abre con triple toque en la esquina
  superior izquierda.
- **⛶ PANTALLA**: pantalla completa.
- **AWAKE**: evita que se apague la pantalla. El navegador solo lo permite en
  **HTTPS o localhost**; en `http://192.168...` el botón aparece como `AWAKE ✕`.
  Alternativa: subir el tiempo de bloqueo de pantalla en Ajustes del móvil.

En el móvil el panel usa dos columnas: CPU y GPU arriba, la gráfica de FPS a
ancho completo y RAM junto a RED debajo. Con el celular girado usa tres columnas
y la tarjeta de FPS ocupa las dos filas de la derecha, con la gráfica más alta.

## FPS (RTSS)

Se leen de la memoria compartida de RivaTuner. Para que funcionen:

- RTSS (o MSI Afterburner) debe estar abierto.
- El juego debe estar en pantalla completa o ventana sin bordes con el OSD activo.
- Si no hay juego activo se muestra `IDLE`; si RTSS no está abierto, `RTSS OFF`.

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

## Problemas frecuentes

**El móvil no conecta**
- Comprueba que está en la misma red Wi-Fi (no en datos móviles).
- En el PC, abre `http://localhost:8080/`: si funciona ahí, es firewall.
- Firewall de Windows → Permitir una aplicación → `PcTelemetryDeck`, o crea una
  regla de entrada TCP para el puerto 8080 en redes privadas.
- Si el router tiene "aislamiento de clientes" (AP isolation), desactívalo.

**Sale `--` en CPU/GPU/RAM**
- Ejecuta como administrador.
- Algunos portátiles/drivers no exponen ciertos sensores; el resto sigue funcionando.

**Sale `500` o "no se pudo abrir el puerto"**
- Otro programa usa el 8080. Arranca con otro puerto: `PcTelemetryDeck.exe 8090`.
- Si ya hay una instancia, el programa lo detecta y no abre una segunda.

**FPS en `RTSS OFF`**
- Abre RTSS/Afterburner. Se reintenta cada 3 segundos automáticamente.

## Estructura

```
PcTelemetryDeck/
├── Program.cs            servidor HTTP + WebSocket + utilidades
├── HardwareReader.cs     CPU/GPU/RAM/red (LibreHardwareMonitor)
├── RtssReader.cs         FPS desde la memoria de RTSS
├── app.manifest          requiere administrador
├── icon.ico              icono del .exe
├── Instalar.ps1          instalación + accesos directos
├── tools/make-icon.ps1   genera iconos
└── wwwroot/
    ├── index.html        HUD (responsive, ajustes, gráfica)
    ├── manifest.json     PWA
    ├── sw.js             service worker (solo útil con HTTPS)
    ├── icon-192.png
    ├── icon-512.png
    └── favicon.png
```

## Seguridad

El panel no tiene contraseña y escucha en todas las interfaces: cualquiera en tu
red local puede verlo. Es para uso doméstico; no lo expongas a Internet sin
poner algo delante (VPN, proxy con autenticación o HTTPS).
