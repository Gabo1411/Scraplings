# Scraplings — Juego de mascotas de cartón — Documento de diseño inicial (borrador v0.1)

> Nombre del proyecto: **Scraplings**

## 1. Concepto en una frase
Simulador de mascotas virtuales donde el jugador crea criaturas dibujando, recortando y pintando una lámina de cartón en un **Taller**, y luego las deja vivir en una **Mesa de juegos** donde interactúan entre sí y con él, al estilo *Tomodachi Life*.

## 2. Decisiones tomadas
| Tema | Decisión |
|---|---|
| Motor | Unity |
| Plataforma / entrada | PC con mouse |
| Presentación | 2D en el taller → criatura extruida a 3D (lámina de cartón con grosor) en la mesa |
| Estructura | Dos espacios: **Taller** (crear) y **Mesa de juegos** (observar/interactuar) |
| Alcance | Desarrollador en solitario, proyecto personal/portfolio |
| Tono | Acogedor y artesanal, con humor absurdo en el comportamiento |
| Persistencia | Solo guardado local: criaturas de la mesa (forma, pintura, accesorios, nombre, posición) y bandeja de accesorios, en JSON + PNG; guardado automático |
| Cara | Los ojos, bocas y cejas son **accesorios**: piezas de cartón que el jugador recorta en una escena aparte y pega sobre la criatura (por defecto no lleva ninguno) |
| Cámara de la mesa | Estilo Sims / Animal Crossing (vista elevada con control de cámara) |
| Rasgos faciales | Ojos, bocas, cejas y otros elementos elegibles |
| Recorte fallido | No hay "mal recorte" como mecánica; se puede descartar el cartón y empezar de nuevo |
| Edición posterior | Tras finalizar se puede editar solo la apariencia, no la forma (editar forma: posible futuro) |
| Elementos faciales | Se pueden dibujar directamente o pegar como recortes de lámina de cartón (con grosor): los **accesorios** |
| Pintura | Solo una cara por ahora; posible futuro: dar vuelta a la criatura y pintar el reverso |
| Movimiento | Como un juguete movido por un niño: saltitos y tambaleo de lado a lado |
| Escenas | Taller y Mesa de juegos son escenas separadas |
| Entrega a la mesa | En la pantalla de pintura, **Finalizar** muestra una vista previa 3D que rota en el aire; abajo a la derecha, **Llevar a la mesa** |
| Mesa de juegos | Tapete de cartón sobre una mesa de madera; cámara estilo Sims/Animal Crossing |
| Comportamiento en la mesa | Deambulan solas a saltitos con tambaleo; el jugador las agarra (por su punto más alto), mueve y suelta. Si se sueltan fuera de la mesa **caen al suelo con físicas reales** (cuerpo rígido de cartón: poco rebote, se vuelcan como les toque y quedan tendidas); tras un momento reaparecen en la mesa en esa misma pose y se paran. Un **cesto de basura** 3D en la esquina inferior derecha de la pantalla borra lo que se arrastra hasta él |
| Vertical slice | Taller + crear una criatura + llevarla a la mesa (sin sistema social aún) |

## 3. Loop central
1. **Taller:** dibujar contorno → recortar siguiendo la línea → pintar/decorar la cara visible → **Finalizar**.
2. Al finalizar, la pieza se extruye y parece una **lámina de cartón recortada** (una sola pieza, sin doblar ni pegar).
3. La criatura pasa a la **Mesa de juegos**, donde vive de forma autónoma.
4. En la mesa el jugador toca/levanta criaturas, coloca objetos y decora, y responde a eventos.
5. Los eventos, pedidos y desbloqueos empujan a volver al taller.

## 4. Taller
- **Dibujo de contorno:** trazo libre con el mouse.
- **Recorte:** el jugador arrastra un cúter 3D siguiendo la línea (deja una ranura, suelta virutas y la pieza se despega dejando un hueco); la precisión/pulso afecta el borde (imperfección artesanal).
- **Personalizar a tu criatura (una sola escena):** pestaña *Pintar* (pincel, borrador, rueda de color) y pestaña *Accesorios* (pegar piezas de cartón sobre la criatura y moverlas, girarlas y escalarlas con gizmos de Mover/Rotar/Escalar; la cámara es libre y se centra en el accesorio seleccionado).
- **Accesorios (escena aparte):** desde la personalización se entra a un taller donde el jugador crea su propio accesorio con el mismo proceso que la criatura: recorte con el cúter (a pulso o automático) → extrusión → pintura. Al guardarlo queda en la **bandeja** de accesorios (desplegable), de donde se arrastra sobre la criatura; ya pegado se agarra y se desplaza, o se afina con los gizmos Mover / Rotar / Escalar (movimiento suavizado, Ctrl para ajustar a pasos).
- **Finalizar:** convierte la pieza en criatura (malla extruida con grosor, borde de cartón corrugado visible).
- Fuera de alcance v1: pliegues, piezas ensambladas, volumen real.

## 5. Mesa de juegos
- Vista tipo mesa/diorama; las criaturas se mueven libremente.
- **Animación procedural automática** sobre la silueta única (rebote, bamboleo, giro, saltito); sin rig dibujado por el jugador.
- **Personalidad:**
  - Rasgos derivados de la forma dibujada (proporciones, puntas, redondez → estilo de movimiento).
  - Rasgos elegidos por el jugador al finalizar (nombre, gustos, voz...).
  - Relaciones entre criaturas (amistad, rivalidad...) que generan anécdotas.
- **Cursor:** un pompón blanco (en la mesa); se agranda al pasar sobre una criatura y se aplasta al agarrarla. La criatura se levanta desde su punto más alto y cuelga del cursor.
- **Decoración:** panel «Decorar la mesa» con objetos de cartón y manualidades (caja, pelota de papel, cojín, rampa, maceta, cubo de juguete). Se agarran y se sueltan como las criaturas; con uno en la mano la rueda o Q/E lo giran y Supr lo quita. Las criaturas esquivan los objetos.
- **Interacción del jugador:** tocar y levantar criaturas, tirarlas al cesto de la pantalla, dar objetos, decorar la mesa, responder a eventos.

## 6. Progresión (mixta)
- Desbloqueo suave de herramientas y materiales (tipos de cartón, pinturas, pegatinas, tijeras).
- Pedidos opcionales de las criaturas que invitan a crear.

## 7. Riesgos técnicos principales (para prototipar primero)
1. **Recorte de contorno** libre → polígono limpio (simplificación, auto-intersecciones, pulso).
2. **Pintura en textura** dinámica sobre la pieza recortada.
3. **Extrusión 2D→3D** de un contorno arbitrario con borde de cartón convincente (triangulación, UVs, normales).
4. **Animación procedural** que se vea bien con cualquier silueta.
5. **Comportamiento/relaciones** emergentes sin que se sienta aleatorio.

## 8. Preguntas abiertas
- Límite de criaturas y tamaño de la mesa (se decide después; primero que funcionen bien).
- ¿Qué tan complejos son los eventos y relaciones tras el vertical slice?
- Edición de la forma recortada tras finalizar (posible mejora futura).
- Referencias visuales, música/sonido.
- Definición de la versión mínima jugable (vertical slice).
