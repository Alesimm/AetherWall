# ADR-0011: Pausar cuando las ventanas tapan el escritorio

- Estado: Aceptado
- Fecha: 2026-12-09

## Contexto
El prototipo 0.0.1 solo pausaba cuando la ventana **en primer plano** cubría el monitor **entero**. En el uso real eso casi nunca ocurre fuera de los juegos: una ventana maximizada deja libre la barra de tareas, así que el vídeo seguía reproduciéndose detrás de un navegador maximizado aunque nadie pudiera verlo. Había además un fallo: una pausa pedida mientras el vídeo aún se estaba abriendo se perdía, porque el reproductor arranca solo al terminar de abrir.

## Decisión
1. El motor enumera las ventanas de nivel superior (`EnumWindows`) y se queda con las **opacas**: visibles, no minimizadas, no ocultas por DWM (*cloaked*), sin `WS_EX_TRANSPARENT`, sin `WS_EX_NOACTIVATE` salvo que estén en primer plano, y, si son *layered*, solo las que declaran alfa 255 sin color clave. Así se descartan las superposiciones invisibles a pantalla completa (la de la gráfica, medidores, atenuadores).
2. Con esos rectángulos, `PausePolicy.IsHidden` (Core, con pruebas) decide por monitor según el modo elegido:
   - **Nunca**.
   - **Solo pantalla completa**: una ventana contiene el monitor entero.
   - **Cuando tapan el escritorio** (por defecto): lo anterior, o la unión de las ventanas deja sin cubrir como mucho el 1 % del área de trabajo. Cubre ventana maximizada y también varias ventanas acopladas.
3. Se reevalúa con los eventos de Windows de primer plano, minimizar, restaurar y fin de movimiento, y cada 500 ms (maximizar con el botón de la barra de título no genera ninguno de esos eventos).
4. Solo se mira cuando hay algo animado en pantalla: con imágenes fijas no se enumera nada.
5. El renderizador de vídeo vuelve a aplicar el estado de pausa al abrirse el archivo.

Se usan los límites visibles de cada ventana (`DWMWA_EXTENDED_FRAME_BOUNDS`), no `GetWindowRect`, que incluye el borde invisible de redimensionado.

## Alternativas consideradas
- **`SHQueryUserNotificationState`**: solo distingue pantalla completa y es global, no por monitor.
- **Comprobar solo `IsZoomed`** de la ventana activa: no detecta ventanas acopladas ni las maximizadas que no están en primer plano.
- **Eventos `EVENT_OBJECT_LOCATIONCHANGE`**: reacción inmediata, pero llegan a cientos por segundo al mover cualquier cosa.

## Consecuencias
+ El fondo se pausa siempre que no se ve, que es lo que el usuario espera.
+ Sigue siendo observación externa: no se abre, lee ni engancha ningún proceso (`docs/GAMING_COMPATIBILITY.md`).
− Hasta 500 ms de retraso al maximizar o restaurar con el ratón.
− Una ventana grande y translúcida que no se declare como tal cuenta como opaca. Para ese caso está el modo "Solo pantalla completa".
− Coste de la enumeración: por debajo de lo medible con vídeo en pausa (0,00 % de CPU en 20 s, ver `docs/BENCHMARKS.md`).
