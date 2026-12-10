using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ClawHub
{
    [Flags]
    internal enum GamepadButtons : ushort
    {
        None = 0, Up = 0x0001, Down = 0x0002, Left = 0x0004, Right = 0x0008,
        LeftShoulder = 0x0100, RightShoulder = 0x0200, A = 0x1000
    }

    internal enum GamepadAction { None, Up, Down, Left, Right, PreviousTab, NextTab, Select }

    internal sealed class GamepadNavigationInput
    {
        private GamepadButtons _previous;
        private GamepadAction _direction;
        private long _repeatAt;
        private bool _initialized;

        internal void Reset() => _initialized = false;

        internal GamepadAction Read(GamepadButtons buttons, long now)
        {
            var direction = (buttons & (GamepadButtons.Up | GamepadButtons.Down | GamepadButtons.Left | GamepadButtons.Right)) switch
            {
                GamepadButtons.Up => GamepadAction.Up,
                GamepadButtons.Down => GamepadAction.Down,
                GamepadButtons.Left => GamepadAction.Left,
                GamepadButtons.Right => GamepadAction.Right,
                _ => GamepadAction.None
            };
            GamepadButtons pressed = buttons & ~_previous;
            _previous = buttons;
            if (!_initialized)
            {
                _initialized = true;
                _direction = direction;
                _repeatAt = long.MaxValue;
                return GamepadAction.None;
            }

            GamepadAction move = GamepadAction.None;
            if (direction != _direction)
            {
                _direction = direction;
                _repeatAt = now + 380;
                move = direction;
            }
            else if (direction != GamepadAction.None && now >= _repeatAt)
            {
                _repeatAt = now + 110;
                move = direction;
            }

            return (pressed & (GamepadButtons.LeftShoulder | GamepadButtons.RightShoulder)) switch
            {
                GamepadButtons.LeftShoulder => GamepadAction.PreviousTab,
                GamepadButtons.RightShoulder => GamepadAction.NextTab,
                _ => (pressed & GamepadButtons.A) != 0 ? GamepadAction.Select : move
            };
        }
    }

    public partial class MainWindow
    {
        private readonly GamepadNavigationInput _gamepadInput = new();
        private readonly bool[] _connectedGamepads = new bool[4];
        private readonly DispatcherTimer _gamepadTimer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) };
        private long _gamepadScanAt;
        private Slider? _gamepadSlider;
        private int _currentTab;

        private ScrollViewer CurrentGamepadPanel => _currentTab switch
        {
            0 => SleepPanel, 1 => DisplayPanel, 2 => Panel2, _ => Panel3
        };

        private void InitializeGamepadNavigation()
        {
            _gamepadTimer.Tick += (_, _) => PollGamepad();
            IsVisibleChanged += (_, _) => UpdateGamepadTimer();
            StateChanged += (_, _) => UpdateGamepadTimer();
            Closed += (_, _) => _gamepadTimer.Stop();
        }

        private void UpdateGamepadTimer()
        {
            if (IsVisible && WindowState != WindowState.Minimized)
            {
                _gamepadTimer.Start();
                return;
            }
            _gamepadTimer.Stop();
            _gamepadInput.Reset();
            SetGamepadSlider(null);
        }

        private void PollGamepad()
        {
            var colorPopup = PickLeftCtrl.GamepadPopup ?? PickRightCtrl.GamepadPopup;
            bool dialog = DialogOverlay.IsVisible;
            if ((!IsActive && colorPopup?.IsKeyboardFocusWithin != true) ||
                (_operationRunning && !dialog) || AppRef.ExitRequested)
            {
                _gamepadInput.Reset();
                SetGamepadSlider(null);
                _gamepadScanAt = 0;
                return;
            }

            long now = Environment.TickCount64;
            bool rescan = now >= _gamepadScanAt;
            if (rescan) _gamepadScanAt = now + 1000;
            GamepadButtons buttons = GamepadButtons.None;
            bool any = false;
            for (uint i = 0; i < _connectedGamepads.Length; i++)
            {
                if (!rescan && !_connectedGamepads[i]) continue;
                _connectedGamepads[i] = InputEngine.TryReadGamepadButtons(i, out var state);
                any |= _connectedGamepads[i];
                buttons |= state;
            }
            if (!any)
            {
                _gamepadInput.Reset();
                SetGamepadSlider(null);
                return;
            }

            var action = _gamepadInput.Read(buttons, now);
            if (action != GamepadAction.None)
                ApplyGamepadAction(action, dialog ? DialogOverlay : colorPopup ?? WindowContent);
        }

        private void ApplyGamepadAction(GamepadAction action, FrameworkElement scope)
        {
            if (action is GamepadAction.PreviousTab or GamepadAction.NextTab)
            {
                if (scope == DialogOverlay) return;
                int step = action == GamepadAction.PreviousTab ? -1 : 1;
                SetGamepadSlider(null);
                SelectTab((_currentTab + step + TabCount) % TabCount);
                FocusGamepadControl(CurrentGamepadPanel);
                return;
            }

            var focused = Keyboard.FocusedElement as FrameworkElement;
            if (focused == null || !IsGamepadControl(focused) || !scope.IsAncestorOf(focused))
            {
                SetGamepadSlider(null);
                FocusGamepadControl(scope == WindowContent ? CurrentGamepadPanel : scope);
                return;
            }

            if (HandleGamepadSliderAction(action, focused)) return;
            if (action == GamepadAction.Select)
            {
                switch (focused)
                {
                    case TextBox text:
                        text.SelectAll();
                        break;
                    case ButtonBase or HelpTip when PresentationSource.FromVisual(focused) is PresentationSource source:
                        // Let WPF run the same click, toggle and command handling as a keyboard selection.
                        focused.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Enter)
                        {
                            RoutedEvent = Keyboard.KeyDownEvent
                        });
                        break;
                }
                return;
            }

            var direction = action switch
            {
                GamepadAction.Up => FocusNavigationDirection.Up,
                GamepadAction.Down => FocusNavigationDirection.Down,
                GamepadAction.Left => FocusNavigationDirection.Left,
                _ => FocusNavigationDirection.Right
            };
            if (focused.PredictFocus(direction) is FrameworkElement next && scope.IsAncestorOf(next) && IsGamepadControl(next))
                FocusGamepadControl(next);
            else if (scope == DialogOverlay && action == GamepadAction.Up) DialogScroll.LineUp();
            else if (scope == DialogOverlay && action == GamepadAction.Down) DialogScroll.LineDown();
        }

        private bool HandleGamepadSliderAction(GamepadAction action, FrameworkElement focused)
        {
            if (focused != _gamepadSlider) SetGamepadSlider(null);
            if (action == GamepadAction.Select && focused is Slider slider)
            {
                SetGamepadSlider(slider == _gamepadSlider ? null : slider);
                return true;
            }
            if (_gamepadSlider is not Slider editing) return false;

            if (action is GamepadAction.Left or GamepadAction.Right)
            {
                var change = action == GamepadAction.Left ? Slider.DecreaseSmall : Slider.IncreaseSmall;
                change.Execute(null, editing);
            }
            // A captured slider keeps all D-pad directions until it is released.
            return true;
        }

        private static bool IsGamepadControl(FrameworkElement element) =>
            element is { IsVisible: true, IsEnabled: true, Focusable: true } &&
            (element is HelpTip || (element is ButtonBase or Slider or TextBox && KeyboardNavigation.GetIsTabStop(element)));

        private static void FocusGamepadControl(FrameworkElement scope)
        {
            var target = IsGamepadControl(scope) ? scope : FindFirstGamepadControl(scope);
            if (target?.Focus() == true) target.BringIntoView();
        }

        private static FrameworkElement? FindFirstGamepadControl(DependencyObject root)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is FrameworkElement element)
                {
                    if (element.Visibility != Visibility.Visible || !element.IsEnabled) continue;
                    if (IsGamepadControl(element)) return element;
                }
                var childTarget = FindFirstGamepadControl(child);
                if (childTarget != null) return childTarget;
            }
            return null;
        }

        private void SetGamepadSlider(Slider? slider)
        {
            if (_gamepadSlider == slider) return;
            if (_gamepadSlider != null)
            {
                _gamepadSlider.LostKeyboardFocus -= GamepadSliderLostFocus;
                _gamepadSlider.ClearValue(Control.BackgroundProperty);
                _gamepadSlider.ClearValue(Control.BorderBrushProperty);
            }
            _gamepadSlider = slider;
            if (slider != null)
            {
                slider.SetResourceReference(Control.BackgroundProperty, "Ghost");
                slider.SetResourceReference(Control.BorderBrushProperty, "Accent");
                slider.LostKeyboardFocus += GamepadSliderLostFocus;
            }
        }

        private void GamepadSliderLostFocus(object sender, KeyboardFocusChangedEventArgs e) => SetGamepadSlider(null);
    }
}
