#pragma once

// Install input interposition hooks. While the settings window is open, the game
// receives no keyboard/mouse input at all and the cursor is released.
void InstallInputBlock();

// Read a physical key without going through our own user32 hooks (used to keep
// ImGui mouse buttons in sync when the game captures the cursor).
bool IsPhysicalKeyDown(int virtualKey);