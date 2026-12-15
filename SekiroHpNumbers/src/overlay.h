#pragma once
#include <Windows.h>

// Read game state and draw the HUD + floating numbers for one frame.
// Must be called between ImGui::NewFrame() and ImGui::Render().
void RenderHud(HWND window);