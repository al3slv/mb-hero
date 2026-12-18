# MB-Hero

Herramienta portable para Windows de diagnóstico **Modbus TCP** y **Modbus RTU** (RS-232/RS-485 y RTU sobre TCP), orientada a técnicos de automatización y control.

Un solo `MB-Hero.exe`, sin instalación ni runtime de .NET previo.

## Funciones

**Maestro (TCP, RTU por COM, RTU sobre TCP)**
- Conexión con timeout y reintentos configurables, mensajes de error con causa probable (puerto cerrado, host inalcanzable, Unit ID incorrecto...).
- Lectura FC01/02/03/04, escritura FC05/06/15/16. Sondeo cíclico con reconexión automática.
- Formatos: U16, S16, hex, binario, U32, S32, Float32, ASCII; orden de palabras ABCD/CDAB/BADC/DCBA.
- Direcciones base 0 o base 1 (estilo 40001). Edición directa en la tabla escribe en el equipo.
- Petición avanzada: cualquier código de función con datos en hex (07, 08, 11, 22, 23, 43...).

**Esclavo simulado (TCP o RTU)**
- Mapa de memoria completo (coils, discrete inputs, input y holding registers), editable.
- Varios equipos simulados en el mismo puerto o bus, cada uno con su Unit ID, memoria y mapa (importado de Excel/CSV, guardable en `.mbsim`).
- Valores iniciales y simulación por registro (rampa, seno, aleatorio, contador...). Varios maestros simultáneos.
- Simulación de mapas con baches (rangos válidos por área, con excepción 02 o sin respuesta), límite de direcciones y retardo de respuesta (provocar timeouts). Valores cambiantes para pruebas.
- Funciones soportadas: 01, 02, 03, 04, 05, 06, 15, 16, 22 (Mask Write), 23 (Read/Write Multiple).

**Escáner de mapa**
- Descubre automáticamente qué direcciones responden en coils, discrete inputs, input y holding registers.
- Lee por bloques y subdivide ante excepción 02 (u opcionalmente 03/04 o timeout) hasta aislar cada bache.
- Resolución, tamaño de bloque, pausa entre consultas y corte por timeouts consecutivos configurables.
- Exporta rangos y valores a CSV; doble clic en un rango válido lo abre en el Maestro.

**Modbus RTU / bus serie**
- Lista de puertos COM con el chip del conversor (FTDI, CH340, CP210x, Prolific, Moxa) y consejos.
- Baudios, datos, paridad, stop; silencio 3.5T automático o manual; fin de trama ajustable para la latencia USB.
- Eco local de conversores half-duplex: detección automática y descarte.
- Control de dirección RS-485 por RTS (alto/bajo al transmitir) o automático.
- Validación de CRC, tramas incompletas, bytes basura (con rescate de la trama válida) y respuestas de otra dirección.
- Autodetección de baudios/paridad/stop de un esclavo.
- Sniffer: monitor pasivo del bus RS-485 que separa peticiones/respuestas por silencio y CRC, con silencio entre tramas.

**Monitor de tráfico**
- Todas las tramas TX/RX en hex con hora (ms), tiempo de respuesta y decodificación.
- Avisos de diagnóstico: respuestas tardías (TID desfasado), Unit ID distinto, Protocol ID inválido, cierre de socket.
- Filtros, pausa, exportación CSV, doble clic para analizar la trama.

**Herramientas**
- Analizador de tramas TCP/RTU campo por campo (detecta tipo, petición/respuesta, errores de longitud y CRC).
- Calculadora CRC-16 Modbus.
- Prueba de red: ping + puerto TCP con diagnóstico.
- Escaneo de Unit ID (útil detrás de gateways TCP/RTU).
- Contadores: peticiones, OK, excepciones, timeouts, errores, % de éxito, tiempos mín/prom/máx.

## Conversores recomendados

USB→RS-485 directo, aislado y con chip FTDI (ej. Waveshare FT232RNL industrial isolated, Moxa UPort 1150I). Evitar cadenas USB→RS-232→RS-485. Terminación de 120 Ω en ambos extremos, polarización y cable de referencia GND.

## Prueba sin hardware

1. Abrir `MB-Hero.exe`.
2. Pestaña **Esclavo**: TCP, puerto `502` (o `5020`), *Iniciar esclavo*. Por defecto hay un equipo con Unit ID `1`.
3. Pestaña **Maestro**: IP `127.0.0.1`, mismo puerto, *Conectar*, *Leer*.
4. Ver las tramas en **Monitor de tráfico**.

También se puede abrir dos instancias del exe (una como maestro, otra como esclavo).

### Simular un instrumento desde su mapa

En **Esclavo › Importar mapa…** elegir un Excel o CSV con columnas como:

| Área | Dirección | Etiqueta | Formato | Escala | Unidad | Valor | Simulación |
|---|---|---|---|---|---|---|---|
| 3x | 0 | Caudal | float | 1 | m3/h | 12.5 | seno 10 30 60 |
| 4x | 10 | Consigna | uint16 | 1 | | 300 | |

- *Valor*: valor inicial en unidades de ingeniería. *Simulación*: `rampa mín máx período`, `seno …`, `triangulo …`, `aleatorio mín máx`, `contador`, `alternar segundos`.
- Se pueden simular varios equipos a la vez, cada uno con su Unit ID, en el mismo puerto o bus.
- *Guardar simulación…* crea un `.mbsim` con todos los equipos para compartir; *Exportar mapa…* lo devuelve a CSV.

## Descarga

Las versiones están en **Releases** (`MB-Hero-vX.Y.Z.exe`), con los cambios en [CHANGELOG.md](CHANGELOG.md).
Cada push también genera el exe en GitHub Actions → workflow **build** → artefacto `MB-Hero-win-x64`.

Requisitos: Windows 10 u 11 de 64 bits. No hace falta instalar .NET (va incluido). Para RTU, el driver del conversor USB.

## Estructura

```
src/MbHero.Core   Protocolo, maestro, esclavo y diagnóstico (independiente del transporte, multiplataforma)
src/MbHero.App    Interfaz WPF (Windows)
tests/            Pruebas unitarias y de integración maestro↔esclavo por TCP
```

El núcleo separa la PDU Modbus del transporte (`IModbusTransport`, `SlaveProcessor`), de modo que RTU sobre puerto serie se agrega como otro transporte sin rehacer la lógica. CRC-16 y el análisis de tramas RTU ya están incluidos.

## Compilar

Requiere .NET 10 SDK en Windows:

```
dotnet test tests/MbHero.Core.Tests
dotnet publish src/MbHero.App -c Release -o publish
```
