# In-Game Request Editor — Plan

Nov 8, 2026 · @bruxdesign · draft 1

## Progress

- **E1: done (Nov 8), branch `editor/e1-spike`.** The cursor trick works. You typed at the start and in the middle of existing text, added lines with Enter, deleted with Backspace and Delete, moved with the arrows, Home and End, pasted two lines with Ctrl+V (line break kept), and closed with Esc (the settings menu didn't open). The draft was still there on reopening. This was also the first Build + Reload through the ModSources junction, and it built fine. Not checked one by one: that game keys (hotbar 1–9, WASD, Space, E) are blocked while typing; the game's search bar relies on the same mechanism. Findings from the game's own code (`Main.GetInputText`, `InputTextSign`, `HandleIME`), which E2 and E3 must follow:
  - **Claim the keyboard in `Update`, and call `HandleIME()` yourself every frame.** `PlayerInput.UpdateInput` resets `WritingText` every update, so the game's `UISearchBar.Update` sets `WritingText` and `CurrentInputTextTakerOverride` in `Update`. `HandleIME()` is what actually switches the game's text input on or off, following `WritingText`. Nothing else calls it while chat is closed, so the text box has to, as the search bar does in `DrawSelf`. Without both, keys like Backspace, Esc and the arrows still work (the game reads them as keys) but typed letters never arrive. The spike hit this first; E2 hit it twice more. First the `HandleIME()` call was dropped in the rewrite. Then `WritingText` was only set in `Update`, and something clears it before drawing. The rule that works: in `DrawSelf`, set `WritingText = true` *immediately* before `HandleIME()`, every frame, as well as in `Update`. On closing, set `WritingText = false` and call `HandleIME()` once, so text input doesn't stay on during play.
  - **`GetInputText` never inserts a line break.** Enter only sets `Main.inputTextEnter`, whatever `allowMultiLine` is. The caller adds `"\n"`, as the sign editor does. This was the second bug.
  - **Ctrl+Enter can't be detected through `inputTextEnter`.** While Ctrl is held, `GetInputText` skips typed characters entirely, so Ctrl+Enter never sets the flag. E3 must read the Enter key from the keyboard state.
  - **Some shortcuts act on the whole string they're given,** which here is everything before the cursor:
    - Ctrl+X and Shift+Delete cut all of it to the clipboard.
    - Ctrl+Z clears it.
    - Ctrl+C and Ctrl+Insert copy only that part.

    The spike reverts any such wipe. E2 needs its own copy, cut and undo, built on a real selection.
  - **Backspace deletes a whole chat tag** (e.g. `[i:Torch]`) in one press, because it uses `ChatManager.ParseMessage`. That's harmless for briefs.
  - **Typed characters arrive through a 10-slot buffer** (`Main.keyInt`, `keyString`, `keyCount`) that each `GetInputText` call empties, so only one text box may read input per frame.
  - **On Windows, Esc arrives as character 27** and sets `inputTextEscape`. Esc closes the editor without opening the settings menu.

- **E2: done (Nov 8), branch `editor/e2-editor`.** The real editor, checked by you in game:
  - typing, mouse click and drag selection, Shift+arrows, Shift+Home/End, Ctrl+A
  - Ctrl+C, X and V on the selection (Ctrl+C with nothing selected leaves the clipboard alone)
  - Ctrl+Z and Ctrl+Y (a typed word is one step), Ctrl+Backspace, Ctrl+Delete, Ctrl+arrows
  - long text with the scroll bar, mouse wheel and Page Up/Down; the 8,000-character counter
  - game keys and the hotbar wheel blocked while typing; Esc closes without the settings menu
  - the "Open Claude request editor" hotkey (no default key; set in Settings → Controls)
  - the draft saved to `Documents\My Games\Terraria\tModLoader\TerrariaBuilder\draft.txt` and still there after Build + Reload

  The code:
  - `UI/Text/TextBuffer.cs` (text, cursor, selection, editing, undo) and `UI/Text/WrapLayout.cs` (word wrap) have no Terraria code. They're covered by 35 unit tests in `tests/EditorTests` (`dotnet test tests/EditorTests`).
  - `UI/RequestEditorState.cs` is the window; `UI/EditorTextArea.cs` handles input and drawing; `UI/EditorSystem.cs` handles opening, the hotkey and the draft file.
  - The draft save falls back to a direct write if a file-sync app or antivirus refuses the rename (tModLoader's own settings save hits that in the same folder).
  - `editor_state` also reports per-key diagnostics (path, focus, queued characters, text input on/off).
- **E3: done (Nov 8), branch `editor/e3-send`.** Passed the test in game. You wrote a request in the editor and sent it ("a floating house roughly 40 blocks up with a way to get there… some gold accessories"). Chat echoed it, and Claude built a floating gray brick house with gold trim and furniture, checked it was valid housing, added a golden-platform ladder, and replied (92.7 s, 10 steps). What's in it:
  - Send button and Ctrl+Enter. Ctrl+Enter is read from the keyboard state, and it only ever sends, so it can't stop a running build.
  - The status line (idle / conversation open / working N s); Send turns into Stop while Claude works.
  - New (fresh conversation) and Clear (undoable).
  - The draft is cleared on send as an undoable edit, so Ctrl+Z brings the request back. The request is also kept in `last-request.txt` next to the draft.
  - One send path, `Chat/AskClaude.cs`, for both the editor and `/mcp <text>`: the same checks, the same chat echo ("You asked Claude: …"), and one 8,000-character limit (`/mcp` was 2,000).
  - Follow-up for the builder, not the editor: Claude couldn't place **Rope**. Ropes and chains are neither furniture nor buildable blocks, so `place_furniture` and `set_tiles` both refuse them, and it used golden platforms instead.
- **E4: done (Nov 8), branch `editor/e4-history-gamepad`.** You chose request history and controller support (the movable panel and templates were skipped for now). Both were checked by you in game.
  - **History.** The last 20 sent requests are kept in `history.json` next to the draft; E3's `last-request.txt` was brought in once. You browse them with the Older and Newer buttons, Alt+Up/Down, or the D-pad. Your unsent draft is set aside and comes back past the newest request. A recall is an undoable edit, and editing a recalled request makes it the draft. The logic is in `UI/Text/RequestHistory.cs`, with no Terraria code. `TextBuffer.ReplaceAll` was added. 48 unit tests in all.
  - **Controller.** While the editor is open: A types with the game's on-screen keyboard (`UIVirtualKeyboard`, opened through `IngameFancyUI.OpenUIState`, as the game does for signs), Y sends, X stops Claude, B closes, and the D-pad browses history. The buttons are read straight from `GamePad.GetState`, and the hint line switches when you use a controller. Character controls and triggers are cleared in `ModPlayer.SetControls` while the editor is open, because `WritingText` only blocks the keyboard. On a controller, you open the editor with the hotkey bound to a button; the game disables chat, so `/mcp` isn't available there. The on-screen keyboard has no line-break key; existing line breaks are kept.
- **Not done (pick up any time):** a movable, resizable panel; starter templates.

## The problem

Terraria's chat box only takes a short line. The text stops at the width of the box on screen, and the box doesn't scroll. That's fine for "/mcp build a small house", but not for a detailed architectural brief. Making the chat line longer would mean patching the game's own chat code, which is fragile across tModLoader updates, and you still couldn't see or edit a long request.

## The goal

Write long, detailed building requests without leaving the game. `/mcp` on its own, or a hotkey, opens a large multi-line text box. **Send** gives the text to Claude exactly as `/mcp <request>` does: same lock-down, same progress lines, and `/mcp undo` takes the whole build back.

```
┌ Ask Claude ─────────────────────────────────────────── 1,240 / 8,000 ┐
│ A three-story manor facing east, gray brick with dark wood trim.     │
│                                                                       │
│ Ground floor: a great hall 20 wide with a fireplace on the north     │
│ wall, a kitchen to the south, a staircase in the north-east corner.  │
│ Second floor: four bedrooms off a central corridor, each with a bed, │
│ chair and lantern...|                                               ▲ │
│                                                                     ▼ │
├───────────────────────────────────────────────────────────────────────┤
│ Claude: idle · conversation open        [New] [Clear] [Close] [Send] │
└───────────────────────────────────────────────────────────────────────┘
```

## How it behaves

- **Opening:** `/mcp` with nothing after it, or a hotkey you set in Settings → Controls. The editor opens with your last draft.
- **Typing:**
  - Enter starts a new line; Backspace and Delete erase.
  - The arrow keys, Home, End, Page Up and Page Down move the cursor, and Ctrl + ←/→ jumps a word at a time.
  - Click to put the cursor anywhere; the scroll wheel scrolls.
  - Ctrl+V pastes, line breaks included.
- **Sending:** the **Send** button or Ctrl+Enter. Chat shows "You asked Claude: *first line…* (1,240 characters)", then the usual progress lines and reply.
- **Closing:** Esc or **Close** keeps the draft. The draft is saved to a file, so it survives Build + Reload and quitting the game. Sending clears it.
- **While it's open:** your character doesn't move or use items, and chat doesn't open. Hotbar keys type text instead of switching items.
- **Status line:**
  - **What Claude is doing:** idle, working (42 s), or a conversation is open.
  - **While Claude works:** **Send** becomes **Stop**.
  - **New** starts a fresh conversation, the same as `/mcp new`.
  - **Clear** empties the draft.
- **Length:** up to 8,000 characters. The counter turns orange near the limit. `/mcp` typed in chat gets the same limit; it's 2,000 today.

## How it works

- **UI:** a tModLoader `UIState` shown through a `UserInterface` in a client-only `ModSystem`: `UpdateUI` runs it, and `ModifyInterfaceLayers` draws it near the top layer.
- **Text input with a cursor:** the game's `Main.GetInputText(oldString, allowMultiLine: true)` (what sign editing uses) handles typing, Backspace, Enter and paste, but only at the *end* of a string. The editor keeps the text in two parts, before and after the cursor, and passes only the part before the cursor. Whatever comes back becomes the new before-part, so typing, Backspace and paste all happen at the cursor. The editor handles the arrows, Home, End, Delete, Page Up/Down and mouse clicks itself, with its own key repeat.
- **Owning the keyboard:** each frame while it's open, the editor sets `PlayerInput.WritingText = true` and `Main.CurrentInputTextTakerOverride` to itself, and calls `Main.instance.HandleIME()`. It draws the IME panel so non-English input works. Hovering the panel sets `mouseInterface`, so clicks don't reach the world.
- **Wrapping and drawing:** the game font measures the text, and long lines wrap at word boundaries. Wrapping is recalculated only when the text or panel width changes. The text is drawn as plain text, so something like `[c/ff0000:...]` in a request isn't treated as a chat colour tag.
- **Testable core:** two plain C# classes with no Terraria code in them:
  - `TextBuffer`: the text, the cursor and the edit operations.
  - `WrapLayout`: turns text into lines, given a function that measures width.

  They're unit tested outside the game in `tests/EditorTests` (xUnit). That project links those two files from the mod and sits outside the mod folder, so tModLoader doesn't compile it into the mod.
- **Sending:** calls the existing `ClaudeBridge.Start(text)`, so the lock-down, undo grouping, progress lines and time limit all apply unchanged.
- **Hot reload:** UI objects are created only on clients (`!Main.dedServ`) and released in `Unload`, with no static event subscriptions. The existing "AssemblyLoadContext still using memory" warning on reload must not get worse.

## Build steps

Each step ends with something to try in the game, like the main build plan.

**E1. Spike: prove the text input (small).** A bare panel with one text area, built on the cursor trick above. Check in game:
- Typing works in the middle of existing text.
- Backspace, Enter and Ctrl+V (with a multi-line paste) all work at the cursor.
- Find out what Ctrl+C and Ctrl+X do.
- Chat doesn't open, the player doesn't move, and the hotbar doesn't change.
- Esc closes the editor instead of opening the settings menu.

Test: write a paragraph, move the cursor into the middle, type, paste, delete.

**E2. The editor.**
- `TextBuffer` and `WrapLayout`, with unit tests.
- The real panel: word-wrapped text area, scroll bar, cursor, click to place, scroll wheel, character counter.
- Opens with `/mcp` and with a hotkey.
- The draft is saved to `Documents\My Games\Terraria\tModLoader\TerrariaBuilder\draft.txt`.

Test: the unit tests pass. In game, write three paragraphs and edit in the middle. Then close, reopen, Build + Reload, and check the draft is still there.

**E3. Sending.**
- Send / Ctrl+Enter, plus the status line and the Stop, New and Clear buttons.
- The 8,000-character limit, in the editor, the bridge and the `/mcp` command.
- The chat echo of what you asked.

Test: write a detailed manor brief of more than 1,000 characters and send it. Claude builds it, Send turns into Stop while it works, and `/mcp undo` takes the whole build back.

**E4. Polish (optional, pick what you want).**
- Selection with Shift + arrows and mouse drag, with copy, cut and delete of the selection.
- Request history: bring back an earlier request to edit and resend.
- A resizable, draggable panel.
- Starter templates, for example a room-by-room outline to fill in.
- Gamepad and Steam Deck support through the game's on-screen keyboard (`UIVirtualKeyboard`).

## Risks

- **The cursor trick depends on `GetInputText`'s details.** In particular, Ctrl+C and Ctrl+X may act on the whole string passed in, not on a selection. E1 exists to check this before anything else is built. If the trick fails, the fallback is to read typed characters directly from the game's text-input buffer, which is more code but well understood.
- **Keys leaking to the game:** some game controls may read the keyboard directly and ignore `WritingText`. E1 checks the obvious ones: movement, hotbar numbers, inventory, Esc and chat.
- **Font coverage:** Terraria's font has no emoji or some symbols, which would show as boxes. That's harmless for building briefs.
- **Hot-reload leaks:** a UI built carelessly can keep the old mod in memory after Build + Reload. Everything is released in `Unload`, and the log is checked after reloads.

## Decisions for you

- **Hotkey:** leave it unassigned until you pick one in Settings → Controls, or give it a default key now?
- **Enter:** in this plan, Enter makes a new line and Ctrl+Enter sends, like an editor. The alternative is chat-like: Enter sends, Shift+Enter makes a new line. Editor-style is safer for long text, since you can't send half a brief by accident.
- **Limit:** 8,000 characters is a long brief, about 1,300 words, and still a small part of what Claude can take in. Raise or lower it?
