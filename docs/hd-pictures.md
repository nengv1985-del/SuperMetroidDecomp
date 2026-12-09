# High-detail (HD) pictures

Rebirth can draw every picture from a high-detail copy, by default **6 times larger**, so artists can draw finer detail
than the cartridge's pixels allow. Only how things look changes. Hit boxes, collision, movement, timing and every other
rule of the game stay in the cartridge's own pixels, so the game plays exactly as before.

## Why hit boxes are not scaled

The game logic runs in SNES pixels on a 256×224 screen. The window is drawn at the window's own resolution, so at 6× a
game pixel covers 6×6 screen pixels. An HD copy is drawn at its picture's normal size, with 6×6 of its own pixels in each
game pixel. Samus's 16-pixel-wide sprite is still 16 game pixels wide and still lines up with her 16-pixel hit box. It
now just carries 96 pixels of drawing across it.

Scaling the hit boxes, positions, speeds and rooms 6× as well would look the same on screen. It would also break the
cartridge accuracy the whole project is built on (recorded movies, physics, enemy behaviour). Nothing needs it.

## Making the HD pictures

The extractor writes the HD copies beside the normal assets:

```
SuperMetroidRebirthAssets "Super Metroid.smc" godot\assets            # 6x, the default
SuperMetroidRebirthAssets --scale=4 "Super Metroid.smc" godot\assets  # another scale (1 to 16)
SuperMetroidRebirthAssets --scale=1 "Super Metroid.smc" godot\assets  # no HD copies, as upstream
```

The game starts the extractor itself when it finds no assets of its version. That run also makes 6× copies.

Afterwards the assets folder holds:

- `pictures/xx/<id>.png`: the normal 1× pictures, as before.
- `hd/pictures/xx/<id>.png`: the same pictures, 6× larger, at the same path under `hd/`.
- `hd/scale.txt`: the scale the copies were made at.

The copies come out enlarged by nearest neighbour, so they look exactly like the originals. They are the canvas: open
any of them in an image editor and paint over it at full resolution. Keep the size exactly 6× the original (or any
whole multiple, the same both ways). The game uses an HD copy only if it is a whole number of times its picture's size.
Otherwise it logs a warning and draws the original.

Maps of regions (`*.regions.png`) are data the game reads pixel by pixel, so they get no HD copy. Pictures so large
that 6× would pass 16384 pixels (Godot's texture limit) are copied at the largest scale that fits, such as 4× for a
4096-pixel-wide backdrop.

**Back up your edited `hd` folder.** Each time the extractor runs, the whole assets folder is made again, `hd` with
it. After a new extraction, copy your edited files back over `hd/`.

Pictures are stored once by content and named by a hash id. Each name the game uses is listed in `pictures.json` with
its file's id, and with any flip or rotation. One file can therefore serve several things, flipped or rotated, and its
HD copy is flipped and rotated with it.

## The HD editor

`tools/hd-editor/hd-editor.html` (also in the Windows download, next to the game) is a picture editor that runs in your
browser. Open it in **Chrome or Edge** on a computer and click **Open game folder…**. Pick the folder that contains
`assets`, and allow the browser to edit it.

- **Rooms:** pick a room from the list and it is drawn from its tiles, with the HD art. Click any tile to see its
  picture. Every other place in the room that uses the same tile is outlined. **Save room picture** saves the whole
  room at HD size, to use as a reference while you paint.
- **Characters & pictures:** browse every picture by its readable name (`samus/body/…`, `enemies/…`, `bosses/…`,
  menus, HUD…), or search by name.
- **Replace with my picture…** (or drop a PNG on the panel) checks the size and offers to resize a picture of the
  right shape. It flips or rotates the picture into the way the file is stored, writes it into `assets/hd/`, and keeps
  your copy, as you painted it, in `my-hd/<name>.png` next to `assets`.
- **Line up my picture over it…** lays a picture of any size over the selected one (Samus, an enemy, a boss frame)
  so you can line it up:
  - **Moving:** drag it, use the arrow keys (Shift: 10 pixels), or type the position.
  - **Sizing:** the mouse wheel sizes it about the pointer, or use the slider or a typed percent.
  - **Fading:** the opacity slider lets you see the original underneath.
  - **Flip left ↔ right:** for a render that faces the other way.
  - **Make the background see-through:** clears the colour at the picture's corners, wherever it joins the edge, with
    a tolerance slider. Use it for a render on a solid backdrop.
  - **Keep the original's shape:** keeps only what lies inside the original's outline.
  - **Snap into place** keeps the size and moves your picture so its solid part lands on the original's outline:
    feet first, then wherever within a few pixels the two outlines overlap most. The panel shows how much they
    overlap. **Size and snap to the original** first makes it as tall as the original.
  - **Next frame: start with this size and settings, snapped** (on by default). After you save a frame, the next
    picture you line up starts at the same size, flip and background settings, already snapped onto its own frame's
    outline. All frames of one move then share one scale and each sits where its original does, so the animation
    stands still in the game.
  **Save as the HD picture** cuts out exactly the frame, at 6× the original, and saves it like a replacement. What lies
  outside the frame is shown dimmed and is not saved.
- **Undo** puts the original back.
- **Re-apply my edits** copies everything in `my-hd` back into `assets/hd/` after the game has made its assets again.
- **Painting a whole room at once:**
  1. Open a room and click **Save room to paint**. This saves the room's tiles as one picture at 6×, with the gaps
     see-through and no background.
  2. Paint over it in your image editor. A separate layer is easiest. Keep the image the same size.
  3. Click **Chop painted room…** and load your picture. It shows over the room so you can line it up:
     - **Opacity:** see through it.
     - **Size:** a slider or an exact percent. It grows and shrinks from the middle.
     - **Position:** typed in the room's pixels, nudged with the arrow buttons, or by dragging it on the room. The arrow
       keys move it 1 pixel, Shift+arrow one tile, and Alt+arrow 1/6 of a pixel.
     - **Reset** fits it back to the room.
     The panel says when it lines up pixel for pixel. Otherwise each tile is resized to fit. Tiles the painting doesn't
     fully cover are left alone.
  4. Click **Chop into tiles**. Each tile you changed is cut out and saved as that tile's HD picture.
  - **Keep each tile's shape** (on by default) takes only your colours and leaves each tile's see-through pixels as
    they were. Then background you painted into the gaps doesn't end up inside the tiles.
  - A tile used in several places gets one picture: the first place you painted it, reading left to right and top to
    bottom. Places painted differently from that one are outlined orange.
  - A picture at another size of the same shape (3×, say) is also cut, and each tile is resized to 6×.
  - **Undo the last chop** puts back every tile the chop changed.

The editor draws a room's tiles and its level background. It does not draw enemies, doors or the backgrounds of
rooms that have their own picture behind them. Find those under **Characters & pictures**.

## What the game does with them

- Every picture loaded is drawn from its HD copy, if there is one. The texture reports the picture's normal size, so
  every position, size, region and box the game uses is unchanged.
- Room tiles are packed into atlas pages. With HD copies, each page is built 6× larger (3072×3072 instead of 512×512)
  and reports 512×512.
- Code that reads a picture's pixels to work something out (outline glows, shot shapes, colours for lighting) still
  reads the normal 1× pixels, so effects behave exactly as before.
- With no `hd/scale.txt`, nothing changes from upstream.

Memory: a 6× copy has 36 times the pixels. Desktop GPUs handle this easily. On Android, a 6× set may be too heavy for
older phones.

## Testing

`godot/engine/tests/content/DetailPictureChecks.cs` checks the HD path with the project's own runner:

```
Godot_v4.7.2-stable_mono --headless --path godot res://engine/tests/test_runner.tscn -- DetailPicture
```

The `HD build` GitHub workflow (`.github/workflows/hd-build.yml`) builds the Windows game with the HD extractor beside
it on every push. Download it from the run's artifacts.
