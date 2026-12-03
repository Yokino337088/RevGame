using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using InputTouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace Revolution
{
    /// <summary>在只启用 Input System 的宿主中，把设备控制量写入 RevInput 的复用快照。</summary>
    internal sealed class RevInputSystemDevice
    {
        /// <summary>一次性建立的键名对照，序列化绑定继续使用 RevKey 名称和编号。</summary>
        private static readonly Key[] Keys = BuildKeys();

        /// <summary>保存最近活动的设备。同一会话空闲帧继承此值。</summary>
        private RevInputDeviceKind _lastKind;

        /// <summary>为宿主安装采集器。播放和禁用域重载的重新进入均复位设备识别。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            var device = new RevInputSystemDevice();
            RevInputUnityHooks.InstallDevice("Unity Input System", device.Poll, device.Reset, ReadAxis);
        }

        /// <summary>恢复空闲设备状态。具体键与触摸的值由引擎下一帧提供。</summary>
        private void Reset()
        {
            _lastKind = RevInputDeviceKind.Unknown;
        }

        /// <summary>将旧键名转换成 Input System 的符号。这一步只在程序集初始化时分配。</summary>
        private static Key[] BuildKeys()
        {
            var keys = new Key[(int)RevKey.JoystickButton0];
            for (int index = 1; index < keys.Length; index++)
            {
                string name = ((RevKey)index).ToString();
                if (name.StartsWith("Alpha", StringComparison.Ordinal))
                {
                    name = "Digit" + name.Substring(5);
                }
                else if (name.StartsWith("Keypad", StringComparison.Ordinal))
                {
                    name = "Numpad" + name.Substring(6);
                }
                else if (name == "Return")
                {
                    name = "Enter";
                }
                else if (name.EndsWith("Control", StringComparison.Ordinal))
                {
                    name = name.Replace("Control", "Ctrl");
                }
                Enum.TryParse(name, true, out keys[index]);
            }
            return keys;
        }

        /// <summary>从已连接的设备采一帧。没有对应设备时保留空快照，不调用旧输入接口。</summary>
        private void Poll(RevInputSnapshot snapshot)
        {
            bool keyboard = ReadKeyboard(Keyboard.current, snapshot);
            bool mouse = ReadMouse(Mouse.current, snapshot);
            bool gamepad = ReadGamepad(Gamepad.current, snapshot);
            bool touch = ReadTouch(Touchscreen.current, snapshot);
            if (touch)
            {
                _lastKind = RevInputDeviceKind.Touch;
            }
            else if (keyboard || mouse)
            {
                _lastKind = RevInputDeviceKind.KeyboardMouse;
            }
            else if (gamepad)
            {
                _lastKind = RevInputDeviceKind.Gamepad;
            }
            snapshot.Device = _lastKind;
        }

        /// <summary>采集已登记的键盘键，保留按下、按住和抬起的三种语义。</summary>
        private static bool ReadKeyboard(Keyboard keyboard, RevInputSnapshot snapshot)
        {
            if (keyboard == null)
            {
                return false;
            }
            bool active = false;
            for (int index = 1; index < Keys.Length; index++)
            {
                if (Keys[index] != Key.None)
                {
                    active |= ReadKey(keyboard[Keys[index]], index, snapshot);
                }
            }
            return active;
        }

        /// <summary>把按钮状态按框架键位编号写入快照，返回它是否有活动。</summary>
        private static bool ReadKey(ButtonControl button, int index, RevInputSnapshot snapshot)
        {
            bool down = button.wasPressedThisFrame;
            bool held = button.isPressed;
            bool up = button.wasReleasedThisFrame;
            snapshot.KeyDown.Set(index, down);
            snapshot.KeyHeld.Set(index, held);
            snapshot.KeyUp.Set(index, up);
            return down || held || up;
        }

        /// <summary>采集鼠标位置、位移、滚轮和五个通用按钮。</summary>
        private static bool ReadMouse(Mouse mouse, RevInputSnapshot snapshot)
        {
            if (mouse == null)
            {
                return false;
            }
            Vector2 position = mouse.position.ReadValue();
            Vector2 delta = mouse.delta.ReadValue();
            Vector2 scroll = mouse.scroll.ReadValue();
            snapshot.MouseX = position.x;
            snapshot.MouseY = position.y;
            snapshot.MouseDeltaX = delta.x;
            snapshot.MouseDeltaY = delta.y;
            snapshot.ScrollX = scroll.x;
            snapshot.ScrollY = scroll.y;
            bool active = delta.sqrMagnitude > 0 || scroll.sqrMagnitude > 0;
            active |= ReadMouseButton(mouse.leftButton, 0, snapshot);
            active |= ReadMouseButton(mouse.rightButton, 1, snapshot);
            active |= ReadMouseButton(mouse.middleButton, 2, snapshot);
            active |= ReadMouseButton(mouse.backButton, 3, snapshot);
            active |= ReadMouseButton(mouse.forwardButton, 4, snapshot);
            return active;
        }

        /// <summary>按约定的鼠标键位顺序写入按键掩码。</summary>
        private static bool ReadMouseButton(ButtonControl button, int index, RevInputSnapshot snapshot)
        {
            byte bit = (byte)(1 << index);
            bool down = button.wasPressedThisFrame;
            bool held = button.isPressed;
            bool up = button.wasReleasedThisFrame;
            if (down)
            {
                snapshot.MouseDown |= bit;
            }
            if (held)
            {
                snapshot.MouseHeld |= bit;
            }
            if (up)
            {
                snapshot.MouseUp |= bit;
            }
            return down || held || up;
        }

        /// <summary>用标准 Gamepad 控件接通常用按钮；未定义的旧编号保持空值。</summary>
        private static bool ReadGamepad(Gamepad gamepad, RevInputSnapshot snapshot)
        {
            if (gamepad == null)
            {
                return false;
            }
            int first = (int)RevKey.JoystickButton0;
            bool active = ReadKey(gamepad.buttonSouth, first, snapshot);
            active |= ReadKey(gamepad.buttonEast, first + 1, snapshot);
            active |= ReadKey(gamepad.buttonWest, first + 2, snapshot);
            active |= ReadKey(gamepad.buttonNorth, first + 3, snapshot);
            active |= ReadKey(gamepad.leftShoulder, first + 4, snapshot);
            active |= ReadKey(gamepad.rightShoulder, first + 5, snapshot);
            active |= ReadKey(gamepad.selectButton, first + 6, snapshot);
            active |= ReadKey(gamepad.startButton, first + 7, snapshot);
            active |= ReadKey(gamepad.leftStickButton, first + 8, snapshot);
            active |= ReadKey(gamepad.rightStickButton, first + 9, snapshot);
            return active || gamepad.leftStick.ReadValue().sqrMagnitude > 0.1225f || gamepad.rightStick.ReadValue().sqrMagnitude > 0.1225f;
        }

        /// <summary>只接受活动触点和本帧释放的触点，避免设备槽保留的终态被重复当成抬起。</summary>
        private static bool ReadTouch(Touchscreen screen, RevInputSnapshot snapshot)
        {
            if (screen == null)
            {
                return false;
            }
            bool active = false;
            foreach (TouchControl touch in screen.touches)
            {
                if (!touch.press.isPressed && !touch.press.wasReleasedThisFrame)
                {
                    continue;
                }
                Vector2 position = touch.position.ReadValue();
                Vector2 delta = touch.delta.ReadValue();
                InputTouchPhase phase = touch.phase.ReadValue();
                RevPointerPhase state = phase == InputTouchPhase.Canceled ? RevPointerPhase.Canceled
                    : touch.press.wasReleasedThisFrame ? RevPointerPhase.Ended
                    : touch.press.wasPressedThisFrame ? RevPointerPhase.Began
                    : delta.sqrMagnitude > 0 ? RevPointerPhase.Moved : RevPointerPhase.Stationary;
                if (!snapshot.AddPointer(new RevPointerSample(touch.touchId.ReadValue(), position.x, position.y, delta.x, delta.y, state)))
                {
                    RevInput.Core.Fail(RevInputErrorReason.TooManyPointers, "新输入适配器超过触摸快照容量。");
                    break;
                }
                active = true;
            }
            return active;
        }

        /// <summary>兼容常用的五个命名轴。新输入的其它轴由项目绑定定义。</summary>
        private static float ReadAxis(string axis)
        {
            Mouse mouse = Mouse.current;
            if (axis == "Mouse X" || axis == "Mouse Y" || axis == "Mouse ScrollWheel")
            {
                if (mouse == null)
                {
                    return 0;
                }
                Vector2 delta = mouse.delta.ReadValue();
                return axis == "Mouse X" ? delta.x : axis == "Mouse Y" ? delta.y : mouse.scroll.ReadValue().y;
            }
            if (axis != "Horizontal" && axis != "Vertical")
            {
                return 0;
            }
            Gamepad gamepad = Gamepad.current;
            Vector2 stick = gamepad == null ? Vector2.zero : gamepad.leftStick.ReadValue();
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return axis == "Horizontal" ? stick.x : stick.y;
            }
            if (axis == "Horizontal")
            {
                return Mathf.Clamp(stick.x + DigitalAxis(keyboard.dKey, keyboard.rightArrowKey, keyboard.aKey, keyboard.leftArrowKey), -1, 1);
            }
            return Mathf.Clamp(stick.y + DigitalAxis(keyboard.wKey, keyboard.upArrowKey, keyboard.sKey, keyboard.downArrowKey), -1, 1);
        }

        /// <summary>允许字母键或方向键驱动同一个轴，两侧同时按住互相抵消。</summary>
        private static int DigitalAxis(KeyControl positive, KeyControl positiveArrow, KeyControl negative, KeyControl negativeArrow)
        {
            return (positive.isPressed || positiveArrow.isPressed ? 1 : 0) - (negative.isPressed || negativeArrow.isPressed ? 1 : 0);
        }
    }
}
