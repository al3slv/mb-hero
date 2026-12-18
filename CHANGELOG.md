# Cambios de MB-Hero

## v0.3.0 (2026-12-18)

- Ícono propio de MB-Hero (escudo azul con onda de señal) en el .exe, la ventana y la barra de tareas.

## v0.2.0 (2026-12-18)

- **Esclavo con varios equipos simulados** en el mismo puerto TCP o bus RTU, cada uno con su Unit ID, memoria y mapa.
- Importar el mapa de un instrumento desde Excel o CSV (columnas Valor y Simulación opcionales) y simularlo sin hardware.
- Guardar y abrir simulaciones (`.mbsim`) para compartir equipos simulados entre compañeros; exportar el mapa de un equipo a CSV.
- Simulación por registro: rampa, seno, triángulo, aleatorio, contador y alternar.
- Opción "Solo responden las direcciones del mapa" para probar el escáner de mapa.
- Etiqueta, unidad y simulación editables en la tabla del esclavo. Ctrl+Enter (o F2) edita el valor.
- Enter aplica el valor de cualquier cuadro de texto.
- Tendencia con botón Iniciar/Detener; descripción y unidad editables desde la lista de series.
- Temas nuevos: Clásico gris y Clásico oscuro; tilde en el tema e idioma elegidos y opción de reiniciar en el momento.
- "Restablecer" tamaño de letra (Ctrl+0).
- Acerca de: versión, aviso, requisitos y ruta del archivo de ajustes. Menú Ayuda > Abrir carpeta de ajustes.
- Corrección: al reimportar un mapa exportado, los formatos Signed16/Unsigned32/Signed32 se leían como Unsigned16.
- Versiones publicadas en GitHub Releases.

## v0.1.0 (2026-12-17)

- Maestro y esclavo Modbus TCP y RTU (puerto COM y RTU sobre TCP), todas las funciones.
- Escáner de mapa de registros, petición avanzada, sniffer RS-485 y autodetección de parámetros serie.
- Lecturas múltiples, formatos, bits, escala, tendencia y panel.
- Perfiles, plantillas, importación de mapas, favoritos, atajos, temas, idioma inglés y registro de datos.
