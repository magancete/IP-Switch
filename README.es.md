<div align="center">

<img src="docs/images/icon.svg" alt="Icono de IP Switch" width="96">

# IP Switch

**Cambia la configuración de red de Windows con un clic.**<br>
Guarda perfiles IPv4 por adaptador y aplícalos desde la app, la bandeja, un atajo, la línea de comandos o automáticamente al conectarte a una WiFi.

[![Build](https://github.com/magancete/IP-Switch/actions/workflows/build.yml/badge.svg)](https://github.com/magancete/IP-Switch/actions/workflows/build.yml)
[![Release](https://img.shields.io/github/v/release/magancete/IP-Switch?label=versi%C3%B3n&color=0078D4)](https://github.com/magancete/IP-Switch/releases/latest)
![Windows 10 | 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D6?logo=windows)
![Portable ~3 MB](https://img.shields.io/badge/portable-~3%20MB-success)
[![Licencia: MIT](https://img.shields.io/badge/licencia-MIT-yellow.svg)](LICENSE)

[**Descargar**](https://github.com/magancete/IP-Switch/releases/latest/download/IPSwitch.exe) ·
[Características](#características) ·
[Uso](#uso) ·
[Compilar](#compilar-desde-el-código) ·
[🇬🇧 English](README.md)

<picture>
  <source media="(prefers-color-scheme: light)" srcset="docs/images/home-light.png">
  <img src="docs/images/home.png" alt="Página de inicio de IP Switch con el estado de cada adaptador" width="820">
</picture>

</div>

> La documentación técnica ([arquitectura](docs/ARCHITECTURE.md), [changelog](CHANGELOG.md), [contribuir](CONTRIBUTING.md)) está en inglés. Esta guía resume el uso en español.

---

## ¿Por qué IP Switch?

Cambiar una IP fija en Windows obliga a pasar cada vez por *Panel de control → Conexiones de red → Propiedades → IPv4*. Si alternas entre la red de la oficina, un laboratorio con direcciones fijas y el DHCP de casa, **IP Switch lo reduce a un clic**, y si un perfil te deja sin conexión, **lo revierte automáticamente**.

- **Sin instalación.** Un único `.exe` de ~3 MB sobre .NET Framework 4.8, que ya viene con Windows 10 (1903+) y 11.
- **Seguro.** Comprueba la conectividad tras cada cambio, con cuenta atrás de reversión automática.
- **Aspecto nativo.** Diseño Fluent con Mica, tema claro y oscuro, como la Configuración de Windows 11.
- **Privado.** Sin telemetría; la única conexión opcional es la comprobación de actualizaciones en GitHub.

## Características

| Perfiles | Formas de aplicar |
|---|---|
| IP estática o DHCP, máscara, puerta de enlace con métrica, DNS | Ventana, vista reducida y panel de la bandeja |
| Direcciones IP y puertas de enlace adicionales (con métrica) | Atajos de teclado globales (p. ej. `Ctrl+Alt+1`) |
| Color, notas, duplicar, buscar y ordenar | Automáticamente al conectarse a una red WiFi |
| Detección del perfil activo | Línea de comandos `--apply "Oficina"` y accesos directos |
| Importar/exportar en JSON | Comprobación de conectividad con reversión automática |

**Adaptadores:** IP, máscara, puerta de enlace, DNS, MAC, velocidad, modo y VLAN; cambiar la VLAN, renovar DHCP, reiniciar, habilitar/deshabilitar, vaciar la caché DNS, ocultar adaptadores (se recuerda) y abrir el panel de redes WiFi de Windows.

**Herramientas de red:** ping, traceroute, consulta DNS, comprobación de puertos TCP, escaneo de subred (IP, MAC y nombre) e IP pública; tabla de rutas IPv4 con alta y baja de rutas estáticas; gráfica de tráfico en vivo por adaptador; captura de paquetes con filtro, detalle y exportación a `.pcap` (sin instalar ningún driver).

**Aplicación:** inglés y español con cambio en caliente, tema claro/oscuro/sistema, instancia única, inicio con Windows opcional, diseño responsivo y DPI por monitor.

## Capturas

<table>
<tr>
<td align="center"><img src="docs/images/profiles.png" alt="Tabla de perfiles" width="520"><br><sub><b>Perfiles</b></sub></td>
<td align="center"><img src="docs/images/compact.png" alt="Vista reducida" width="260"><br><sub><b>Vista reducida</b></sub></td>
</tr>
<tr>
<td align="center"><img src="docs/images/settings.png" alt="Ajustes" width="420"><br><sub><b>Ajustes</b></sub></td>
<td align="center"><img src="docs/images/editor.png" alt="Editor de perfiles" width="380"><br><sub><b>Editor de perfiles</b></sub></td>
</tr>
<tr>
<td align="center"><img src="docs/images/tools.png" alt="Herramientas con un ping a la puerta de enlace" width="420"><br><sub><b>Herramientas</b> — ping, traceroute, DNS, puertos, escaneo de red</sub></td>
<td align="center"><img src="docs/images/traffic.png" alt="Tráfico con gráficas en directo" width="420"><br><sub><b>Tráfico</b> — últimos 60 segundos por adaptador</sub></td>
</tr>
<tr>
<td align="center" colspan="2"><img src="docs/images/capture.png" alt="Captura con un fichero .pcap abierto" width="520"><br><sub><b>Captura</b> — paquetes IPv4, filtro, detalle y .pcap para Wireshark</sub></td>
</tr>
</table>

## Primeros pasos

1. Descarga [`IPSwitch.exe`](https://github.com/magancete/IP-Switch/releases/latest/download/IPSwitch.exe) de la última versión.
2. Colócalo donde quieras (p. ej. `C:\Herramientas\` o una memoria USB) y ejecútalo. Acepta el aviso UAC: cambiar la IP requiere administrador. Si lo vuelves a abrir mientras está en marcha, solo se trae al frente, sin otro aviso.
3. En **Inicio**, pulsa **Guardar como perfil** en un adaptador, o crea uno en **Perfiles → Añadir perfil**.

> [!TIP]
> SmartScreen puede avisar de que el ejecutable no está firmado: pulsa *Más información → Ejecutar de todas formas*. Puedes verificar la descarga con el fichero `IPSwitch.exe.sha256` publicado en cada versión.

**Requisitos:** Windows 10 1903 o posterior, o Windows 11 (probado en x64) · .NET Framework 4.8 (incluido) · permisos de administrador.

**Desinstalar:** desactiva *Iniciar con Windows* en Ajustes si lo activaste y borra `IPSwitch.exe` y la carpeta `%AppData%\IPSwitch`.

## Uso

### Aplicar un perfil con seguridad

1. Se guarda una instantánea de la configuración actual del adaptador.
2. Se aplica el perfil con `netsh` (dirección, IP adicionales y DNS).
3. Se hace ping a la puerta de enlace (o al host que elijas) durante unos segundos.
4. Si no responde, aparece **«¿Mantener esta configuración de red?»** y se restaura la anterior al agotarse la cuenta atrás.

### Vista reducida y bandeja

- **Vista reducida**: botón de la barra de título, junto a minimizar. Ventana pequeña y redimensionable con un botón por perfil; puede quedarse siempre visible y atenuarse cuando no está activa. Su alto se ajusta siempre a tus adaptadores.
- **Icono de bandeja**: clic = panel rápido; doble clic = ventana; clic derecho = *Aplicar perfil ▸*. El tooltip muestra el perfil activo o la IP de cada adaptador.

### VLAN

Windows no tiene VLAN nativas en las ediciones de escritorio: las etiqueta el driver del adaptador, mediante su propiedad *VLAN ID* (una VLAN por adaptador). Si el driver la tiene, Inicio muestra la VLAN del adaptador y un botón **VLAN** para cambiarla, y los perfiles pueden fijar un *ID de VLAN* en *Avanzado* (0 quita la VLAN; vacío la deja como esté). El adaptador se reinicia unos segundos al cambiarla. Si un adaptador no muestra la opción, actualiza su driver desde la web del fabricante: los drivers antiguos (p. ej. Realtek de 2017) no incluyen la propiedad.

### Herramientas, rutas y tráfico

- **Herramientas**: elige una herramienta, escribe el destino y pulsa **Ejecutar**. *Ping* envía 4 pings, o uno por segundo hasta que lo detengas si marcas **Continuo**; *Traceroute* muestra cada router del camino; *Consulta DNS* resuelve nombres y direcciones IP en ambos sentidos; *Comprobar puertos* admite listas y rangos (`80, 443, 8000-8010`, hasta 1024 puertos); *Escanear subred* busca los dispositivos de una red de hasta 1022 direcciones (`192.168.1.0/24`) con su MAC y su nombre, útil para ver qué direcciones están libres antes de crear un perfil; *IP pública* muestra la dirección que usa tu conexión en Internet. El destino se rellena con tu puerta de enlace o tu red local. *Ping* y *Traceroute* tienen **Configuración avanzada**: la **dirección de origen** (desde cuál de tus IP, y por tanto por qué adaptador, salen los paquetes), el tiempo de espera y, en el ping, número de pings, intervalo, tamaño del paquete, TTL y *No fragmentar* (con un paquete grande revela la MTU del camino); en traceroute, saltos máximos y *Resolver nombres de host*.
- **Rutas**: la tabla de rutas IPv4. **Añadir ruta** crea una ruta estática (destino como `10.8.0.0/16`, puerta de enlace, adaptador y métrica) que se aplica al momento y, con *Mantener tras reiniciar*, sobrevive a un reinicio. El botón de la papelera elimina una ruta. Las rutas que Windows mantiene por su cuenta (en vínculo, loopback, multidifusión) se ocultan salvo que marques *Mostrar rutas del sistema*.
- **Tráfico**: velocidad de descarga y subida de cada adaptador conectado con una gráfica de los últimos 60 segundos, actualizada cada segundo mientras la página está abierta.

### Captura de paquetes

La pestaña **Captura** muestra en vivo los paquetes IPv4 de una de tus direcciones, sin instalar ningún driver de captura: elige la dirección (adaptador), pulsa **Iniciar** y cada paquete aparece con su hora, origen, destino, protocolo, longitud y un resumen (flags TCP, consultas y respuestas DNS, DHCP, ICMP, la primera línea de HTTP, el nombre del servidor en conexiones TLS…).

- **Filtro**: palabras separadas por espacios que deben cumplirse todas: un protocolo (`tcp`, `dns`), un puerto (`443`), una dirección o su comienzo (`192.168.1.`) o un texto del resumen; con `!` delante se excluye (`!udp`).
- **Detalle**: selecciona un paquete para ver los campos de sus cabeceras y el volcado hexadecimal.
- **Guardar / abrir**: la captura (lo que muestra el filtro) se guarda como fichero `.pcap` clásico, que Wireshark abre; también se pueden abrir ficheros `.pcap` (Ethernet o IP).
- La captura sigue en marcha mientras usas otras pestañas (lanza un ping en *Herramientas* y vuelve) y se detiene sola al llegar a 50 000 paquetes.

Es un vistazo rápido, no un sustituto de Wireshark. Windows entrega estos paquetes a partir de la cabecera IP, así que no hay tramas Ethernet (ni ARP, ni direcciones MAC, ni etiquetas VLAN), ni tráfico IPv6 o de loopback, y pueden faltar algunos paquetes salientes. Para algo más profundo, guarda la captura y ábrela en Wireshark, o captura allí.

### Atajos y WiFi automática

En el editor (**Avanzado**) puedes asignar un atajo global con al menos un modificador y, en adaptadores WiFi, el SSID que aplica el perfil al conectarte a esa red.

### Línea de comandos

```text
IPSwitch.exe [opciones]

  --apply "Nombre"   Aplica el perfil y sale (0 = correcto, 1 = error, 2 = no existe)
  --minimized        Inicia oculto en el área de notificación
  --compact          Inicia en vista reducida
  --help             Muestra la ayuda
```

`--apply` sirve para scripts y el Programador de tareas. Si IP Switch ya está abierto, la orden se le reenvía y se devuelve su código de salida. *Crear acceso directo en el escritorio* (menú ⋯ de un perfil) crea un acceso que ejecuta `--apply` para ese perfil.

### Actualizaciones

Con *Buscar actualizaciones* activado, IP Switch muestra una barra en la parte superior de la ventana cuando hay una versión nueva (y un punto en el icono de Ajustes); **Actualizar ahora** descarga el nuevo `IPSwitch.exe` de GitHub, comprueba su SHA-256, sustituye el ejecutable y se reinicia; tus perfiles y ajustes siguen en `%AppData%\IPSwitch`. Si algo falla, sigue funcionando la versión actual sin cambios.

### Ajustes

| Sección | Opciones |
|---|---|
| Apariencia | Tema, idioma, siempre visible, atenuar la vista reducida |
| Página de perfiles | Columnas visibles |
| Comprobación de conexión | Activar, host a comprobar (vacío = puerta de enlace), tiempo antes de revertir |
| Sistema y comportamiento | Iniciar con Windows, clic en la bandeja, cerrar al área de notificación, confirmar al salir |
| Acerca de | Actualizaciones (aviso al iniciar y **actualización en un clic**), carpeta de datos, **informar de un error o proponer una mejora** |

## Datos y privacidad

| Fichero | Contenido |
|---|---|
| `%AppData%\IPSwitch\profiles.json` | Perfiles |
| `%AppData%\IPSwitch\settings.json` | Ajustes, incluidos los adaptadores ocultos |

- Los datos **nunca** se guardan junto al ejecutable. Los de versiones portables anteriores (`IPSwitch-data` junto al `.exe`) se copian la primera vez.
- La variable de entorno `IPSWITCH_DATA_DIR` cambia la carpeta (uso totalmente portable, pruebas).
- IP Switch no recopila nada. La comprobación de actualizaciones es opcional; solo se descarga una versión nueva al pulsar *Actualizar ahora*, y solo se instala si su SHA-256 coincide con el publicado. *Informar de un error* abre GitHub en tu navegador; no se envía nada automáticamente. La herramienta *IP pública* consulta `api.ipify.org` solo cuando la ejecutas; las demás solo hablan con los hosts que escribas. Los paquetes capturados se quedan en memoria hasta que vacíes la lista o cierres la aplicación, y solo se escriben en el fichero `.pcap` que decidas guardar.

## Compilar desde el código

Requisitos: Windows, [.NET SDK](https://dotnet.microsoft.com/download) 8 o posterior y el *targeting pack* de .NET Framework 4.8.

```powershell
git clone https://github.com/magancete/IP-Switch.git
cd IP-Switch
./build.ps1          # comprobaciones + compilación Release (0 avisos) + tests → artifacts\IPSwitch.exe
```

Más detalles (estructura, pruebas, CI) en el [README en inglés](README.md#building-from-source) y en [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Solución de problemas

| Problema | Solución |
|---|---|
| «No se pudo aplicar…» con un mensaje de `netsh` | Es el mensaje de Windows. Revisa que la IP no esté repetida y que el adaptador esté habilitado. |
| Se revierte aunque la red funciona | La puerta de enlace no responde a ping. Indica otro host en *Ajustes → Host a comprobar* o desactiva la comprobación. |
| Un atajo no funciona | Otra aplicación lo usa (verás un aviso). Elige otro. |
| No arranca con Windows, o falla un acceso directo de perfil, tras mover el `.exe` | Ábrelo una vez desde la nueva ubicación: la tarea de inicio y los accesos directos del escritorio se actualizan solos. |
| No aparece un adaptador | Puede estar oculto o ser un adaptador virtual excluido. |
| Al abrirlo no pasa nada | Ya está en ejecución: busca su icono en el área de notificación. |

## Contribuir

Errores, ideas y pull requests son bienvenidos: consulta [CONTRIBUTING.md](CONTRIBUTING.md). Desde la app, **Ajustes → Acerca de → Informar de un error o proponer una mejora** abre el [selector de issues](https://github.com/magancete/IP-Switch/issues/new/choose). Problemas de seguridad: [SECURITY.md](SECURITY.md).

## Licencia

[MIT](LICENSE) © 2026 Carlos Magán. Dependencias incrustadas, todas MIT: [WPF-UI](https://github.com/lepoco/wpfui), [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) y [Costura.Fody](https://github.com/Fody/Costura).
