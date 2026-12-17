namespace MbHero.App.Localization;

/// <summary>Traducciones español → inglés de la interfaz.</summary>
internal static class StringsEn
{
    public static readonly Dictionary<string, string> Map = new()
    {
        // Pestañas y títulos
        ["Maestro"] = "Master", ["Esclavo"] = "Slave", ["Tendencia"] = "Trend", ["Panel"] = "Panel",
        ["Escáner de mapa"] = "Map scanner", ["Bus serie RS-485"] = "RS-485 serial bus", ["Monitor de tráfico"] = "Traffic monitor",
        ["Herramientas"] = "Tools", ["Registro de datos"] = "Data logging", ["Conexión"] = "Connection", ["Escritura"] = "Write",
        ["Esclavo simulado"] = "Simulated slave", ["Mapa de memoria"] = "Memory map", ["Simulación de fallas y datos"] = "Fault and data simulation",
        ["Maestros conectados"] = "Connected masters", ["Maestros conectados:"] = "Connected masters:",
        ["Analizador de tramas (TCP o RTU)"] = "Frame analyzer (TCP or RTU)", ["Calculadora CRC-16 Modbus (RTU)"] = "Modbus CRC-16 calculator (RTU)",
        ["Diagnóstico de red y direcciones"] = "Network and address diagnostics", ["Escaneo de Unit ID / direcciones de esclavo"] = "Unit ID / slave address scan",
        ["Puerto serie (para sniffer y autodetección)"] = "Serial port (for sniffer and auto-detection)", ["Autodetectar baudios y paridad"] = "Auto-detect baud rate and parity",
        ["Sniffer: monitor pasivo del bus RS-485"] = "Sniffer: passive RS-485 bus monitor", ["Áreas"] = "Areas", ["Rango y velocidad"] = "Range and speed",
        ["Criterio de bache"] = "Gap criteria", ["Petición avanzada (cualquier función)"] = "Advanced request (any function)", ["Series"] = "Series",
        ["Conversor de valores"] = "Value converter",

        // Botones
        ["Conectar"] = "Connect", ["Desconectar"] = "Disconnect", ["Leer"] = "Read", ["Sondeo"] = "Poll", ["Detener"] = "Stop",
        ["+ Nueva lectura"] = "+ New read", ["Cerrar lectura"] = "Close read", ["Leer todas"] = "Read all", ["Sondeo todas"] = "Poll all",
        ["Escribir"] = "Write", ["Enviar"] = "Send", ["Analizar"] = "Analyze", ["Analizar trama"] = "Analyze frame", ["Limpiar"] = "Clear",
        ["Exportar CSV"] = "Export CSV", ["Calcular"] = "Calculate", ["Probar conexión"] = "Test connection", ["Escanear"] = "Scan", ["Cancelar"] = "Cancel",
        ["Escanear mapa"] = "Scan map", ["Leer rango en Maestro"] = "Read range in Master", ["Aplicar"] = "Apply", ["Aplicar al Maestro"] = "Apply to Master",
        ["Autodetectar"] = "Auto-detect", ["Escuchar bus"] = "Listen to bus", ["Poner a cero"] = "Clear to zero", ["Reiniciar contadores"] = "Reset counters",
        ["Reiniciar mín/máx"] = "Reset min/max", ["Iniciar esclavo"] = "Start slave", ["Detener esclavo"] = "Stop slave", ["Detener sondeo"] = "Stop polling",
        ["Iniciar registro"] = "Start logging", ["Detener registro"] = "Stop logging", ["Abrir carpeta"] = "Open folder", ["Elegir..."] = "Browse...",
        ["Convertir"] = "Convert",

        // Etiquetas
        ["IP / Host:"] = "IP / Host:", ["Puerto:"] = "Port:", ["Unit ID / Esclavo:"] = "Unit ID / Slave:", ["Timeout (ms):"] = "Timeout (ms):",
        ["Reintentos:"] = "Retries:", ["Pausa mín. (ms):"] = "Min. gap (ms):", ["Reconectar"] = "Reconnect", ["Nombre:"] = "Name:", ["Función:"] = "Function:",
        ["Inicio:"] = "Start:", ["Cantidad:"] = "Quantity:", ["Base 1"] = "1-based", ["Intervalo ms:"] = "Interval ms:", ["Formato:"] = "Format:",
        ["Orden 32 bits:"] = "32-bit order:", ["Orden 32:"] = "32-bit order:", ["Mostrar:"] = "Show:", ["Hex/Bin/Signo"] = "Hex/Bin/Signed",
        ["Mín/Máx/Cambios"] = "Min/Max/Changes", ["Configuración (etiqueta, escala...)"] = "Settings (label, scale...)",
        ["Bits de la fila seleccionada"] = "Bits of selected row", ["Editar valor en la tabla escribe en el equipo"] = "Editing a value in the table writes to the device",
        ["Dirección:"] = "Address:", ["Valor(es):"] = "Value(s):", ["Función (hex):"] = "Function (hex):", ["Datos (hex):"] = "Data (hex):",
        ["ciclos:"] = "cycles:", ["últ.:"] = "last:", ["Bits 15→0:"] = "Bits 15→0:", ["IP local:"] = "Local IP:", ["Unit ID / Dirección:"] = "Unit ID / Address:",
        ["Área:"] = "Area:", ["Desde dirección:"] = "From address:", ["Cantidad visible:"] = "Visible count:", ["Direcciones base 1"] = "1-based addresses",
        ["Límite de direcciones:"] = "Address limit:", ["Retardo respuesta (ms):"] = "Response delay (ms):", ["Válidas (área actual):"] = "Valid (current area):",
        ["Simular valores cambiantes (Input Reg. y Discrete Inputs)"] = "Simulate changing values (Input Reg. and Discrete Inputs)",
        ["No responder en direcciones inválidas (provoca timeout)"] = "Do not answer invalid addresses (causes timeout)",
        ["Desde:"] = "From:", ["Hasta:"] = "To:", ["Tamaño de bloque:"] = "Block size:", ["Resolución:"] = "Resolution:", ["Pausa entre consultas (ms):"] = "Delay between requests (ms):",
        ["Abortar tras N timeouts:"] = "Abort after N timeouts:", ["Excepción 02 (dirección ilegal) siempre se trata como bache."] = "Exception 02 (illegal address) is always treated as a gap.",
        ["También excepción 03/04"] = "Also exception 03/04", ["También timeout (equipo que no responde)"] = "Also timeout (device does not answer)",
        ["Mostrar solo rangos válidos"] = "Show valid ranges only", ["Esclavo:"] = "Slave:", ["Registro:"] = "Register:", ["Timeout:"] = "Timeout:",
        ["Sin paridad"] = "No parity", ["Par"] = "Even", ["Impar"] = "Odd", ["Probar 2 bits de stop"] = "Try 2 stop bits", ["Detener al encontrar"] = "Stop when found",
        ["Auto-desplazar"] = "Auto-scroll", ["Tramas OK:"] = "Frames OK:", ["Con error:"] = "With errors:", ["Baudios:"] = "Baud:", ["Datos:"] = "Data:",
        ["Paridad:"] = "Parity:", ["Stop:"] = "Stop:", ["Dirección RS-485:"] = "RS-485 direction:", ["Eco local:"] = "Local echo:", ["Fin trama (ms):"] = "End of frame (ms):",
        ["Pausar"] = "Pause", ["Solo avisos y errores"] = "Warnings and errors only", ["Mostrar eventos INFO"] = "Show INFO events", ["Filtro:"] = "Filter:",
        ["Avisos/errores:"] = "Warnings/errors:", ["IP:"] = "IP:", ["Pausa"] = "Pause", ["Ventana:"] = "Window:", ["Escala Y automática"] = "Auto Y scale",
        ["Y mín:"] = "Y min:", ["Y máx:"] = "Y max:", ["Rueda: zoom · Arrastrar: desplazar · Doble clic: tiempo real"] = "Wheel: zoom · Drag: pan · Double click: real time",
        ["Peticiones:"] = "Requests:", ["OK:"] = "OK:", ["Excepciones:"] = "Exceptions:", ["Timeouts:"] = "Timeouts:", ["Errores:"] = "Errors:", ["Éxito:"] = "Success:",
        ["Tiempo de respuesta:"] = "Response time:", ["Alarma <"] = "Alarm <", ["Rango"] = "Range", ["Etiqueta"] = "Label", ["cambios"] = "changes",
        ["mín"] = "min", ["máx"] = "max", ["Carpeta:"] = "Folder:", ["Prefijo:"] = "Prefix:", ["Modo:"] = "Mode:", ["Cada (s):"] = "Every (s):",
        ["Iniciar a las (HH:mm):"] = "Start at (HH:mm):", ["Detener a las (HH:mm):"] = "Stop at (HH:mm):", ["Duración (min):"] = "Duration (min):",
        ["Iniciar sondeo de todas las lecturas al comenzar"] = "Start polling all reads when logging starts", ["Filas registradas:"] = "Rows written:", ["Archivo:"] = "File:",

        // Columnas
        ["Dir."] = "Addr.", ["Valor (doble clic: escribir)"] = "Value (double click: write)", ["Hex"] = "Hex", ["Binario"] = "Binary", ["Con signo"] = "Signed",
        ["Mín"] = "Min", ["Máx"] = "Max", ["Cambios"] = "Changes", ["Últ. cambio"] = "Last change", ["Formato fila"] = "Row format", ["Escala"] = "Scale",
        ["Offset"] = "Offset", ["Decimales"] = "Decimals", ["Unidad"] = "Unit", ["Dirección"] = "Address", ["Valor (doble clic para editar)"] = "Value (double click to edit)",
        ["Hora"] = "Time", ["Canal"] = "Channel", ["Trama (hex)"] = "Frame (hex)", ["Detalle"] = "Detail", ["Bytes"] = "Bytes", ["Campo"] = "Field",
        ["Significado"] = "Meaning", ["Resultado"] = "Result", ["Área"] = "Area", ["Desde"] = "From", ["Hasta"] = "To", ["Cantidad"] = "Quantity", ["Estado"] = "Status",
        ["Configuración"] = "Settings", ["Eco"] = "Echo", ["Silencio ms"] = "Silence ms",

        // Opciones
        ["01 Read Coils (0x)"] = "01 Read Coils (0x)", ["Entero sin signo 16"] = "Unsigned 16", ["Entero con signo 16"] = "Signed 16", ["Hexadecimal"] = "Hexadecimal",
        ["Sin signo 32"] = "Unsigned 32", ["Con signo 32"] = "Signed 32", ["ABCD (big-endian, estándar)"] = "ABCD (big-endian, standard)",
        ["CDAB (palabras invertidas)"] = "CDAB (word swap)", ["BADC (bytes invertidos)"] = "BADC (byte swap)", ["DCBA (little-endian)"] = "DCBA (little-endian)",
        ["Ninguna (N)"] = "None (N)", ["Par (E)"] = "Even (E)", ["Impar (O)"] = "Odd (O)", ["Automático (conversor)"] = "Automatic (converter)",
        ["RTS alto al transmitir"] = "RTS high on transmit", ["RTS bajo al transmitir"] = "RTS low on transmit", ["Auto (detectar)"] = "Auto (detect)",
        ["Sí, descartar eco"] = "Yes, discard echo", ["No hay eco"] = "No echo", ["Modbus RTU (puerto COM)"] = "Modbus RTU (COM port)",
        ["RTU sobre TCP (conversor serie-Ethernet)"] = "RTU over TCP (serial-Ethernet converter)", ["Detectar automáticamente"] = "Detect automatically",
        ["Petición (maestro → esclavo)"] = "Request (master → slave)", ["Respuesta (esclavo → maestro)"] = "Response (slave → master)",
        ["En cada lectura"] = "On every read", ["Cada N segundos"] = "Every N seconds", ["Todo"] = "All",

        // Ayudas
        ["Reintentos ante timeout"] = "Retries on timeout", ["Reconexión automática durante el sondeo"] = "Automatic reconnection while polling",
        ["Máx. 125 registros o 2000 bits por petición"] = "Max. 125 registers or 2000 bits per request",
        ["Si un float/32 bits se ve absurdo, pruebe CDAB: muchos PLC invierten las palabras."] = "If a float/32-bit value looks wrong, try CDAB: many PLCs swap words.",
        ["EN PAUSA (doble clic: tiempo real)"] = "PAUSED (double click: real time)",
        ["Vista desplazada (doble clic: tiempo real)"] = "Panned view (double click: real time)",
        ["Marque la casilla \"Tendencia\" en las filas de una lectura (pestaña Maestro) y active el sondeo."] = "Tick the \"Trend\" box on rows of a read (Master tab) and start polling.",
        ["Archivo"] = "File", ["Nuevo perfil"] = "New profile", ["Abrir perfil..."] = "Open profile...", ["Guardar perfil"] = "Save profile",
        ["Guardar perfil como..."] = "Save profile as...", ["Guardar como plantilla..."] = "Save as template...", ["Recientes"] = "Recent", ["Plantillas de equipos"] = "Device templates",
        ["Importar mapa (CSV / Excel)..."] = "Import map (CSV / Excel)...", ["Exportar mapa CSV..."] = "Export map CSV...", ["Salir"] = "Exit",
        ["Lecturas"] = "Reads", ["Nueva lectura"] = "New read", ["Leer lectura actual"] = "Read current", ["Sondeo lectura actual"] = "Poll current",
        ["Favoritos"] = "Favorites", ["Guardar lectura actual en favoritos"] = "Add current read to favorites", ["Quitar favoritos"] = "Clear favorites",
        ["Ver"] = "View", ["Tema"] = "Theme", ["Clásico"] = "Classic", ["Moderno claro"] = "Modern light", ["Moderno oscuro"] = "Modern dark",
        ["Tamaño de letra"] = "Font size", ["Aumentar"] = "Larger", ["Reducir"] = "Smaller", ["Normal"] = "Normal", ["Idioma"] = "Language",
        ["Ayuda"] = "Help", ["Atajos de teclado"] = "Keyboard shortcuts", ["Acerca de MB-Hero"] = "About MB-Hero", ["Conectar / desconectar"] = "Connect / disconnect",
        ["Conversor de valores"] = "Value converter", ["Valor:"] = "Value:",
        ["Muchos manuales usan 40001 = Holding 0. Con base 1 se resta 1 antes de enviar."] = "Many manuals use 40001 = Holding 0. With 1-based, 1 is subtracted before sending.",
        ["Varios valores separados por espacio. Coils: 1/0 u ON/OFF."] = "Several values separated by spaces. Coils: 1/0 or ON/OFF.",
        ["Ventanas de lectura simultáneas, cada una con su función, rango e intervalo"] = "Simultaneous read windows, each with its own function, range and interval",
        ["Tiempo mínimo entre peticiones, sumando todas las lecturas. Evita saturar equipos lentos o gateways."] = "Minimum time between requests across all reads. Avoids overloading slow devices or gateways.",
        ["Congela la vista; los datos se siguen registrando"] = "Freezes the view; data keeps being recorded",
        ["Quitar de la tendencia"] = "Remove from trend", ["Actualizar lista de puertos"] = "Refresh port list",
        ["Puertos COM detectados, con el chip del conversor USB"] = "Detected COM ports, with the USB converter chip",
        ["Algunos conversores se alimentan de la señal DTR."] = "Some converters are powered from the DTR line.",
        ["Filtra por canal, detalle o bytes hex"] = "Filter by channel, detail or hex bytes",
        ["El esclavo respondió con un código de excepción Modbus"] = "The slave answered with a Modbus exception code",
        ["Errores de protocolo (trama inválida) o de conexión"] = "Protocol (invalid frame) or connection errors",
        ["Ping ICMP + apertura de conexión TCP al puerto"] = "ICMP ping + TCP connection to the port",
        ["Clic para cambiar el bit (escribe el registro en Holding Registers)"] = "Click to toggle the bit (writes the Holding Register)",
        ["Pegue una trama en hex (desde el monitor, Wireshark, un manual o un sniffer serie):"] = "Paste a hex frame (from the monitor, Wireshark, a manual or a serial sniffer):",
        ["Usa la conexión de la pestaña Maestro (TCP, RTU o RTU sobre TCP). Envía FC03 (1 registro) a cada dirección; una excepción Modbus también indica que el equipo existe."] =
            "Uses the Master tab connection (TCP, RTU or RTU over TCP). Sends FC03 (1 register) to each address; a Modbus exception also means the device exists.",
        ["Usa la conexión y el Unit ID de la pestaña Maestro. Lee por bloques; cuando el equipo responde con excepción (o no responde), divide el bloque hasta ubicar exactamente los baches del mapa."] =
            "Uses the Master tab connection and Unit ID. Reads in blocks; when the device answers with an exception (or does not answer), the block is split until the exact gaps are found.",
        ["Prueba 1200 a 115200 baudios con las paridades elegidas, enviando FC03 al esclavo. También detecta si el conversor tiene eco local."] =
            "Tries 1200 to 115200 baud with the selected parities, sending FC03 to the slave. Also detects converter local echo.",
        ["Indicadores de los registros marcados como \"Panel\" en las lecturas del Maestro. Con ⚙ se configura el rango del medidor y las alarmas (valor fuera de rango en rojo)."] =
            "Indicators for registers marked \"Panel\" in the Master reads. Use ⚙ to set the gauge range and alarms (out-of-range values in red).",
        ["Destino"] = "Destination", ["Cuándo registrar"] = "When to log", ["Solo filas con etiqueta"] = "Labeled rows only",
        ["Guarda en CSV los valores de todas las lecturas del Maestro (con escala, etiqueta y unidad). Un archivo por día; se abre directamente en Excel."] =
            "Saves the values of all Master reads to CSV (with scale, label and unit). One file per day; opens directly in Excel.",
        ["Vacío = inmediatamente"] = "Empty = immediately", ["Vacío = sin hora de fin"] = "Empty = no end time", ["0 = sin límite"] = "0 = no limit",
        ["Sesión anterior restaurada."] = "Previous session restored.", ["Perfil guardado:"] = "Profile saved:", ["Plantilla guardada:"] = "Template saved:",
        ["agregado a favoritos."] = "added to favorites.", ["El tema se aplica al reiniciar MB-Hero."] = "The theme is applied when MB-Hero restarts.",
        ["No se encontraron registros en el archivo."] = "No registers found in the file.", ["¿Reemplazar las lecturas actuales? (No = agregar)"] = "Replace the current reads? (No = append)",
        ["¿Las direcciones del archivo están en base 1 (la primera es 1, no 0)?\n\nLas direcciones estilo 40001 / 30001 se convierten automáticamente."] =
            "Are the file addresses 1-based (the first one is 1, not 0)?\n\n40001 / 30001 style addresses are converted automatically.",
        ["No hay filas con etiqueta para exportar. Active 'Configuración' en una lectura y escriba etiquetas."] = "There are no labeled rows to export. Enable 'Settings' in a read and type labels.",
        ["Ej.: 3.14 (float), -1 (con signo), 0x1A2B (hex), 100000 (32 bits)"] = "E.g.: 3.14 (float), -1 (signed), 0x1A2B (hex), 100000 (32-bit)",
        ["Muchos manuales usan 40001 = Holding 0. Con base 1 se resta 1 a la dirección antes de enviarla."] = "Many manuals use 40001 = Holding 0. With 1-based, 1 is subtracted before sending.",
    };
}
