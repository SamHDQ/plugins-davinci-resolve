# Plugins de DaVinci Resolve

App para Windows que **identifica los plugins de DaVinci Resolve que tienes instalados** y los **actualiza a la última versión**.

![Captura de la app](docs/captura.png)

## Cómo funciona

1. **Identificar mis plugins:** al abrir la app busca en todas las carpetas de plugins de DaVinci Resolve:
   - Efectos de vídeo **OFX** (`C:\Program Files\Common Files\OFX\Plugins`)
   - Audio **VST3** y **VST2** para Fairlight
   - **Fusion**: Fuses, Macros, Scripts, plantillas y Reactor
   - **DCTL** y plugins de **integración**
2. **Comprobar versiones:** compara cada plugin con su última versión usando **winget**, el actualizador oficial de Windows.
   - 🟠 **Nueva versión:** queda marcado para actualizar.
   - 🟢 **Al día:** ya tienes la última versión.
   - 🔵 **Buscar en la web:** no tiene actualizador automático. Abre la búsqueda de la última versión.
3. **Actualizar:** actualiza los plugins marcados, uno a uno y desde su fuente oficial.

Con doble clic en un plugin se abre su carpeta.

## Descargar

Descarga `PluginsResolve.exe` desde la última versión en [Releases](../../releases/latest) y ábrelo. No hace falta instalarlo.

## Actualizar la app

En **⚙ Ajustes → Buscar actualizaciones**, la app consulta este repositorio. Si hay una versión nueva, la descarga, se reemplaza a sí misma y se reinicia.
Por defecto también lo comprueba al abrirse. Si hay versión nueva, el botón de Ajustes lo avisa.

## Compilar

No hace falta instalar nada: usa el compilador de C# que trae Windows (.NET Framework 4).

```powershell
.\compilar-plugins.ps1
```

## Publicar una versión nueva

1. Sube el número en `Updater.Version`, dentro de `PluginsResolve.cs` (por ejemplo, `1.0.1`).
2. Compila con `.\compilar-plugins.ps1`.
3. Publica la versión con el `.exe` adjunto:

```powershell
gh release create v1.0.1 PluginsResolve.exe --title "v1.0.1" --notes "Qué ha cambiado"
```

Las apps que ya están instaladas la detectarán desde Ajustes.

## Limitaciones

- Solo se actualizan solos los plugins que conoce winget. Muchos plugins de pago (Sapphire, Neat Video…) se actualizan con su propio programa o desde la web del fabricante.
- Las macros, scripts y DCTL son archivos sueltos sin número de versión.
- Los paquetes de Reactor se actualizan desde el propio Reactor, dentro de Fusion.
