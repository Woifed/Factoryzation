using System.Numerics;
using Factoryzation.Common.Ecs;
using Factoryzation.Game.Ecs;
using Factoryzation.Common.Items;
using Factoryzation.Common.Math;
using Factoryzation.Client.Models;
using Factoryzation.Common.World;
using Factoryzation.Common.World.Strategies;
using Factoryzation.Game.World;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.Windowing;

namespace Factoryzation.Client;

using Factoryzation.Common;
using Factoryzation.Game.Content;

using Factoryzation.Engine;

public partial class Game
{

	private void OnKeyDown(IKeyboard keyboard, Key key, int code)
	{
		if (_menu != null)
		{
			_gameState = _menu.State;
		}
		if (key == Key.F9)
		{
			if (_profiler.Enabled)
			{
				_profiler.Disable();
				Console.WriteLine("[Profiler] disabled.");
			}
			else
			{
				_profiler.Enable();
				Console.WriteLine("[Profiler] enabled.");
			}
		}
		if (_gameState != GameState.Playing)
		{
			if (key == Key.Escape && _gameState == GameState.WorldSelect && _menu != null && _menu.CancelPendingDelete())
			{
				// Окно подтверждения удаления закрыто — остаёмся на экране выбора мира
			}
			else if (key == Key.Escape && (_gameState == GameState.CreateWorld || _gameState == GameState.WorldSelect || _gameState == GameState.MultiplayerConnect))
			{
				_gameState = GameState.MainMenu;
				_menu.State = GameState.MainMenu;
			}
			if (key == Key.Escape && _gameState == GameState.Settings)
			{
				_gameState = GameState.Paused;
				_menu.State = GameState.Paused;
			}
			if (key == Key.Escape && _gameState == GameState.Paused)
			{
				_gameState = GameState.Playing;
				_menu.State = GameState.Playing;
				_mouseCaptured = true;
				if (_mouse != null)
				{
					_lastMousePos = _mouse.Position;
					_mouse.Cursor.CursorMode = CursorMode.Disabled;
				}
			}
			if (_gameState == GameState.MultiplayerConnect && _menu != null && key == Key.Backspace)
			{
				if (_menu.ConnectIpFocused && _menu.ConnectIp.Length > 0)
					_menu.ConnectIp = _menu.ConnectIp.Substring(0, _menu.ConnectIp.Length - 1);
				else if (_menu.ConnectPortFocused && _menu.ConnectPort.Length > 0)
					_menu.ConnectPort = _menu.ConnectPort.Substring(0, _menu.ConnectPort.Length - 1);
			}
			if (_gameState == GameState.CreateWorld && _menu != null && _menu.SeedFocused)
			{
				if (key == Key.Backspace && _menu.SeedInput.Length > 0)
				{
					_menu.SeedInput = _menu.SeedInput.Substring(0, _menu.SeedInput.Length - 1);
					_menu.ApplySeedInput();
				}
				else if (key == Key.Enter || key == Key.KeypadEnter)
				{
					_menu.ApplySeedInput();
					_menu.SeedFocused = false;
				}
			}
			if (_gameState == GameState.CreateWorld && _menu != null && _menu.NameFocused)
			{
				if (key == Key.Backspace && _menu.NameInput.Length > 0)
				{
					_menu.NameInput = _menu.NameInput.Substring(0, _menu.NameInput.Length - 1);
				}
				else if (key == Key.Enter || key == Key.KeypadEnter)
				{
					_menu.ApplyNameInput();
					_menu.NameInput = _menu.WorldName;
					_menu.NameFocused = false;
				}
			}
			return;
		}
		if (_chat != null && _chat.IsOpen)
		{
			switch (key)
			{
			case Key.Escape:
				_chat.Close();
				_mouseCaptured = true;
				if (_mouse != null)
				{
					_lastMousePos = _mouse.Position;
					_mouse.Cursor.CursorMode = CursorMode.Disabled;
				}
				break;
			default:
				if (key != Key.KeypadEnter)
				{
					bool ctrl = _keyboard != null && (_keyboard.IsKeyPressed(Key.ControlLeft) || _keyboard.IsKeyPressed(Key.ControlRight));
					switch (key)
					{
					case Key.Backspace:
						if (ctrl) _chat.BackspaceWord(); else _chat.Backspace();
						_chatSuggestionIndex = 0;
						break;
				case Key.Tab:
					InsertSelectedSuggestion();
					break;
				case Key.Left:
					if (ctrl) _chat.MoveCursorLeftWord(); else _chat.MoveCursorLeft();
					break;
				case Key.Right:
					if (ctrl) _chat.MoveCursorRightWord(); else _chat.MoveCursorRight();
					break;
				case Key.Home:
					_chat.MoveCursorHome();
					break;
				case Key.End:
					_chat.MoveCursorEnd();
					break;
				case Key.Up:
					{
						if (!_chatPlayerTyping)
						{
							if (_chatHistory.Count > 0)
							{
								if (_chatHistoryIndex == -1)
								{
									_chatHistoryDraft = _chat.Input;
									_chatHistoryIndex = _chatHistory.Count - 1;
								}
								else if (_chatHistoryIndex > 0)
								{
									_chatHistoryIndex--;
								}
								_chat.SetInput(_chatHistory[_chatHistoryIndex]);
								_chatPlayerTyping = false;
							}
							break;
						}
					string[] filteredSuggestions = ChatCommands.GetSuggestions(_chat.Input);
					if (filteredSuggestions.Length != 0)
					{
						_chatSuggestionIndex--;
						if (_chatSuggestionIndex < 0)
						{
							_chatSuggestionIndex = filteredSuggestions.Length - 1;
						}
					}
						break;
					}
					case Key.Down:
					{
						if (!_chatPlayerTyping)
						{
							if (_chatHistoryIndex != -1)
							{
								if (_chatHistoryIndex < _chatHistory.Count - 1)
								{
									_chatHistoryIndex++;
									_chat.SetInput(_chatHistory[_chatHistoryIndex]);
								}
								else
								{
									_chatHistoryIndex = -1;
									_chat.SetInput(_chatHistoryDraft);
								}
								_chatPlayerTyping = false;
							}
							break;
						}
						string[] suggestions = ChatCommands.GetSuggestions(_chat.Input);
						if (suggestions.Length != 0)
						{
							_chatSuggestionIndex++;
							if (_chatSuggestionIndex >= suggestions.Length)
							{
								_chatSuggestionIndex = 0;
							}
						}
						break;
					}
					}
					break;
				}
				goto case Key.Enter;
			case Key.Enter:
			{
			string submittedText = _chat.Submit();
			_mouseCaptured = true;
			if (_mouse != null)
			{
				_lastMousePos = _mouse.Position;
				_mouse.Cursor.CursorMode = CursorMode.Disabled;
			}
			if (!string.IsNullOrWhiteSpace(submittedText))
			{
				AddChatHistory(submittedText);
				ExecuteChatCommand(submittedText);
			}
				_chatHistoryIndex = -1;
				break;
			}
			}
			return;
		}
		switch (key)
		{
		case Key.Escape:
			if (_inventoryOpen)
			{
				CancelDrag();
				_inventory?.DropHeld();
				_inventoryOpen = false;
				_mouseCaptured = true;
				if (_mouse != null)
				{
					_lastMousePos = _mouse.Position;
					_mouse.Cursor.CursorMode = CursorMode.Disabled;
				}
			}
			else if (_gameState == GameState.Paused)
			{
				_gameState = GameState.Playing;
				_menu.State = GameState.Playing;
				_mouseCaptured = true;
				if (_mouse != null)
				{
					_lastMousePos = _mouse.Position;
					_mouse.Cursor.CursorMode = CursorMode.Disabled;
				}
			}
			else
			{
				_gameState = GameState.Paused;
				_menu.State = GameState.Paused;
				_mouseCaptured = false;
				if (_mouse != null)
				{
					_mouse.Cursor.CursorMode = CursorMode.Normal;
				}
			}
			return;
		case Key.E:
			_inventoryOpen = !_inventoryOpen;
			if (_inventoryOpen)
			{
				_mouseCaptured = false;
				if (_mouse != null)
				{
					_mouse.Cursor.CursorMode = CursorMode.Normal;
				}
				return;
			}
			CancelDrag();
			_inventory?.DropHeld();
			_mouseCaptured = true;
			if (_mouse != null)
			{
				_lastMousePos = _mouse.Position;
				_mouse.Cursor.CursorMode = CursorMode.Disabled;
			}
			return;
		case Key.Q:
			HandleDropKey();
			return;
		}
		if (_inventoryOpen)
		{
			return;
		}
		if (key == Key.F1)
		{
			_mouseCaptured = !_mouseCaptured;
			if (_mouse != null)
			{
				if (_mouseCaptured)
				{
					_lastMousePos = _mouse.Position;
				}
				_mouse.Cursor.CursorMode = (_mouseCaptured ? CursorMode.Disabled : CursorMode.Normal);
			}
		}
		if (key == Key.F11)
		{
			ToggleFullscreen();
		}
		switch (key)
		{
		case Key.F3:
			if (_keyboard.IsKeyPressed(Key.V))
			{
				// F3+V (wireframe) доступно только в креативе.
				if (_gameMode != GameMode.Creative)
					break;
				_wireframeMode = !_wireframeMode;
				_renderer?.SetWireframeMode(_wireframeMode);
				WeaponRenderer? reloadWeaponRenderer = _weaponRenderer;
				if (reloadWeaponRenderer != null)
				{
					reloadWeaponRenderer.WireframeMode = _wireframeMode;
				}
			}
			else
			{
				_showFps = !_showFps;
			}
			break;
		case Key.V:
			if (_keyboard.IsKeyPressed(Key.F3))
			{
				// F3+V (wireframe) доступно только в креативе.
				if (_gameMode != GameMode.Creative)
					break;
				_wireframeMode = !_wireframeMode;
				_renderer?.SetWireframeMode(_wireframeMode);
				WeaponRenderer? weaponRenderer = _weaponRenderer;
				if (weaponRenderer != null)
				{
					weaponRenderer.WireframeMode = _wireframeMode;
				}
			}
			break;
		}
		int slotFromKey = key switch
		{
			Key.Number1 => 0,
			Key.Number2 => 1,
			Key.Number3 => 2,
			Key.Number4 => 3,
			Key.Number5 => 4,
			Key.Number6 => 5,
			Key.Number7 => 6,
			Key.Number8 => 7,
			Key.Number9 => 8,
			_ => -1,
		};
		int selectedSlot = slotFromKey;
		if (selectedSlot >= 0)
		{
			_selectedSlot = selectedSlot;
		}
		if (key == Key.R && IsHoldingWeapon())
		{
			StartReload();
		}
		if (key == Key.F && IsHoldingWeapon())
		{
			_weaponRenderer?.TriggerInspect();
		}
		if (key == Key.T)
		{
			_chat.Open();
			_chatSuggestionIndex = 0;
			_chatHistoryIndex = -1;
			_chatPlayerTyping = false;
			_chatSuppressNextChar = true;
			_mouseCaptured = false;
			if (_mouse != null)
			{
				_mouse.Cursor.CursorMode = CursorMode.Normal;
			}
		}
	}

	private void OnKeyChar(IKeyboard keyboard, char c)
	{
		if (_gameState == GameState.Playing && _chat != null && _chat.IsOpen)
		{
			if (_chatSuppressNextChar)
			{
				_chatSuppressNextChar = false;
			}
			else if (c >= ' ' && c != '\uffff')
			{
				_chat.AppendChar(c);
				_chatSuggestionIndex = 0;
				_chatHistoryIndex = -1;
				_chatPlayerTyping = true;
			}
		}
		else if (_gameState == GameState.MultiplayerConnect && _menu != null)
		{
			if (c >= ' ' && c != '�')
			{
				if (_menu.ConnectIpFocused)
					_menu.ConnectIp += c;
				else if (_menu.ConnectPortFocused)
					_menu.ConnectPort += c;
			}
		}
		else if (_gameState == GameState.CreateWorld && _menu != null && _menu.SeedFocused)
		{
			if ((char.IsDigit(c) || c == '-') && _menu.SeedInput.Length < 12)
			{
				_menu.SeedInput += c;
				_menu.ApplySeedInput();
			}
		}
		else if (_gameState == GameState.CreateWorld && _menu != null && _menu.NameFocused)
		{
			if (c >= ' ' && c != '�' && _menu.NameInput.Length < 24)
			{
				_menu.NameInput += c;
			}
		}
	}

	private void OnMouseDown(IMouse mouse, MouseButton button)
	{
		if (_menu != null)
		{
			_gameState = _menu.State;
		}
		if (_gameState != GameState.Playing)
		{
		if (button != MouseButton.Left)
		{
			return;
		}
		Vector2 position = mouse.Position;
		_menu?.HandleMouseDown(position.X, position.Y, _window.Size.X, _window.Size.Y);
		MenuUI? menu = _menu;
		if (menu != null && menu.QuitRequested)
		{
			_window.Close();
			return;
		}
	MenuUI? startMenu = _menu;
	if (startMenu != null && startMenu.StartGameRequested)
	{
		_menu.StartGameRequested = false;
		StartGame(_menu.StartGameSeed ?? 42, _menu.SelectedGameMode);
	}
	MenuUI? loadMenu = _menu;
	if (loadMenu != null && loadMenu.LoadSaveRequested)
	{
		_menu.LoadSaveRequested = false;
		string saveName = _menu.LoadSaveName ?? "";
		LoadGame(saveName);
	}
	MenuUI? multiplayerMenu = _menu;
	if (multiplayerMenu != null && multiplayerMenu.MultiplayerRequested)
	{
		_menu.MultiplayerRequested = false;
		StartMultiplayer(false, _menu.ConnectIp, ParsePort(_menu.ConnectPort));
	}
	if (multiplayerMenu != null && multiplayerMenu.HostGameRequested)
	{
		_menu.HostGameRequested = false;
		StartMultiplayer(true, _menu.ConnectIp, ParsePort(_menu.ConnectPort));
	}
	MenuUI pauseMenu = _menu;
	if (pauseMenu != null && pauseMenu.ResumeRequested)
	{
		_menu.ResumeRequested = false;
		_gameState = GameState.Playing;
		_menu.State = GameState.Playing;
		_mouseCaptured = true;
		if (_mouse != null)
		{
			_lastMousePos = _mouse.Position;
			_mouse.Cursor.CursorMode = CursorMode.Disabled;
		}
	}
	if (pauseMenu != null && pauseMenu.ReturnToMainMenuRequested)
	{
		_menu.ReturnToMainMenuRequested = false;
		SaveGame();
		_audio?.StopPlaylist();
		_gameState = GameState.MainMenu;
		_menu.State = GameState.MainMenu;
		_mouseCaptured = false;
		if (_mouse != null)
		{
			_mouse.Cursor.CursorMode = CursorMode.Normal;
		}
	}
	if (pauseMenu != null && pauseMenu.SettingsRequested)
	{
		_menu.SettingsRequested = false;
		_gameState = GameState.Settings;
		_menu.State = GameState.Settings;
	}
	if (pauseMenu != null && pauseMenu.SettingsBackRequested)
	{
		_menu.SettingsBackRequested = false;
		_gameState = GameState.Paused;
		_menu.State = GameState.Paused;
	}
	if (_menu != null && _menu.SettingsChanged)
	{
		_menu.SettingsChanged = false;
		ApplySettings(_menu.Settings);
	}
	}
		else if (_inventoryOpen && button == MouseButton.Left)
		{
			Vector2 mousePos = mouse.Position;
			bool lastClickStartedEmptyHanded = _inventory != null && !_inventory.HasHeldItem;
			bool isDoubleClick = _lastInventoryClickTime >= 0f && _totalTime - _lastInventoryClickTime <= 0.25f && _lastClickStartedEmptyHanded;
			_lastInventoryClickTime = _totalTime;
			_lastClickStartedEmptyHanded = lastClickStartedEmptyHanded;
			Storage storage;
			int slot;
			if (isDoubleClick && _inventory.HasHeldItem)
			{
				_inventory.GatherHeld();
				if (_openStorage != null)
				{
					_inventory.GatherFromOther(_openStorage);
				}
			}
			else if (_inventory != null && _inventory.HasHeldItem && TryGetInventorySlotAt(mousePos.X, mousePos.Y, _window.Size.X, _window.Size.Y, out storage, out slot) && storage != null && storage.CanAccept(slot, _inventory.HeldBlock, _inventory.HeldItem))
			{
				_isDragging = true;
				_dragStorage = storage;
				_dragSlots.Clear();
				_dragSlots.Add(slot);
			}
			else
			{
				HandleInventoryClick(mousePos.X, mousePos.Y, _window.Size.X, _window.Size.Y, rightClick: false, isDoubleClick);
			}
		}
		else if (_inventoryOpen && button == MouseButton.Right)
		{
			Vector2 lastMousePosition = mouse.Position;
			HandleInventoryClick(lastMousePosition.X, lastMousePosition.Y, _window.Size.X, _window.Size.Y, rightClick: true);
		}
	}

	private void OnMouseUp(IMouse mouse, MouseButton button)
	{
		if (_menu != null)
		{
			_gameState = _menu.State;
		}
		if (_gameState != GameState.Playing)
		{
			_menu?.HandleMouseUp();
		}
		else if (_isDragging && button == MouseButton.Left && _inventory != null && _dragStorage != null)
		{
			FinalizeDrag();
		}
	}

	private void OnMouseMove(IMouse mouse, Vector2 position)
	{
		if (_menu != null)
		{
			_gameState = _menu.State;
		}
		if (_gameState != GameState.Playing)
		{
			return;
		}
		if (_mouseCaptured)
		{
			float deltaX = position.X - _lastMousePos.X;
			float deltaY = position.Y - _lastMousePos.Y;
			float sens = _gameSettings?.MouseSensitivity ?? 0.2f;
			_yaw += deltaX * sens;
			_pitch -= deltaY * sens;
			_pitch = MathHelper.Clamp(_pitch, -89f, 89f);
		}
		_lastMousePos = position;
		if (_isDragging && _inventory != null && _dragStorage != null && _inventory.HasHeldItem && TryGetInventorySlotAt(position.X, position.Y, _window.Size.X, _window.Size.Y, out Storage storage, out int slot) && storage == _dragStorage && _dragStorage.CanAccept(slot, _inventory.HeldBlock, _inventory.HeldItem) && !_dragSlots.Contains(slot))
		{
			_dragSlots.Add(slot);
		}
	}

	private void OnMouseScroll(IMouse mouse, ScrollWheel scroll)
	{
		if (_menu != null)
		{
			_gameState = _menu.State;
		}
		if (_gameState != GameState.Playing)
		{
			_menu?.HandleScroll(scroll.Y);
		}
		else
		{
			if (_chat != null && _chat.IsOpen)
			{
				return;
			}
			if (_inventoryOpen && _openStorage != null)
			{
				int scrollStep = ((scroll.Y > 0f) ? (-1) : ((scroll.Y < 0f) ? 1 : 0));
				_openScrollOffset += scrollStep;
				if (_openScrollOffset < 0)
				{
					_openScrollOffset = 0;
				}
			}
			else
			{
				int slotStep = ((scroll.Y > 0f) ? 1 : ((scroll.Y < 0f) ? (-1) : 0));
				if (slotStep != 0)
				{
					_selectedSlot = ((_selectedSlot - slotStep) % 9 + 9) % 9;
				}
			}
		}
	}

	private void ToggleFullscreen()
	{
		_isFullscreen = !_isFullscreen;
		_window.WindowState = (_isFullscreen ? WindowState.Fullscreen : WindowState.Normal);
		UpdateViewport();
	}

	private void ApplySettings(GameSettings settings)
	{
		if (_isFullscreen != settings.Fullscreen)
		{
			_isFullscreen = settings.Fullscreen;
			_window.WindowState = (_isFullscreen ? WindowState.Fullscreen : WindowState.Normal);
			UpdateViewport();
		}
		_audio?.UpdateVolume(settings.MasterVolume);
		CameraSyncSystem.BaseFov = settings.Fov;
		if (_world != null)
		{
			// В мультиплеере клиентская дистанция симуляции авторитетна за
			// сервером: она придёт ServerConfig'ом. Меняем локально только на
			// хосте/в одиночной; хост уведомит клиентов через ServerConfig.
			bool serverOwnsSimDistance = _isMultiplayer && !_isHost;
			if (!serverOwnsSimDistance)
			{
				_world.RenderDistance = settings.SimulationDistance;
				_world.SimulationDistance = settings.SimulationDistance;
				// Хост: рассылаем новую дистанцию всем подключённым клиентам.
				if (_isMultiplayer && _isHost)
				{
					foreach (var kv in _knownPlayers)
						if (kv.Key != (_multiplayer?.LocalPlayerId ?? 0))
							_newPlayers.Enqueue(kv.Key);
				}
			}
			_world.LodDistance = settings.LodDistance;
			if (_isMultiplayer && !_isHost && settings.GrassDistance > _world.SimulationDistance)
				settings.GrassDistance = _world.SimulationDistance;
		}
		if (_renderer != null)
		{
			_renderer.GrassDistance = settings.GrassDistance;
			_renderer.WorldSaturation = settings.WorldSaturation;
		}
		_gameSettings.Save();
	}

	private void OnResize(Vector2D<int> size)
	{
		UpdateViewport();
	}

	private void UpdateViewport()
	{
		if (_gl != null)
		{
			Vector2D<int> size = _window.Size;
			_gl.Viewport(0, 0, (uint)size.X, (uint)size.Y);
			if (size.Y > 0)
			{
				_aspectRatio = (float)size.X / (float)size.Y;
			}
			_renderer?.Resize(size.X, size.Y);
		}
	}
}
