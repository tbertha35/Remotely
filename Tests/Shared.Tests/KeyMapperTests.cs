using Remotely.Desktop.Native.Windows;
using System.Runtime.Versioning;
using static Remotely.Desktop.Native.Windows.User32;

namespace Remotely.Shared.Tests;

/// <summary>
/// The expected values are what a physical US keyboard sends.
/// </summary>
[TestClass]
[SupportedOSPlatform("windows")]
public class KeyMapperTests
{
    private readonly nint _layout = GetKeyboardLayout(0);

    [TestInitialize]
    public void Init()
    {
        if ((_layout & 0xFFFF) != 0x409)
        {
            Assert.Inconclusive("These tests need a US keyboard layout.");
        }
    }

    [TestMethod]
    [DataRow('a', 0x1E)]
    [DataRow('A', 0x1E)]
    [DataRow('1', 0x02)]
    [DataRow('!', 0x02)]
    [DataRow('@', 0x03)]
    [DataRow('_', 0x0C)]
    [DataRow('?', 0x35)]
    public void Characters_HaveScanCodes(char character, int scanCode)
    {
        Assert.IsTrue(KeyMapper.TryGetKey(character, _layout, out var key));
        Assert.AreEqual(scanCode, KeyMapper.GetScanCode(key, _layout));
        Assert.IsFalse(KeyMapper.IsExtendedKey(key));
    }

    [TestMethod]
    [DataRow(VirtualKey.SHIFT, 0x2A, false)]
    [DataRow(VirtualKey.CONTROL, 0x1D, false)]
    [DataRow(VirtualKey.MENU, 0x38, false)]
    [DataRow(VirtualKey.RETURN, 0x1C, false)]
    [DataRow(VirtualKey.TAB, 0x0F, false)]
    [DataRow(VirtualKey.RMENU, 0x38, true)]
    [DataRow(VirtualKey.LEFT, 0x4B, true)]
    [DataRow(VirtualKey.DELETE, 0x53, true)]
    [DataRow(VirtualKey.LWIN, 0x5B, true)]
    [DataRow(VirtualKey.APPS, 0x5D, true)]
    [DataRow(VirtualKey.SNAPSHOT, 0x37, true)]
    [DataRow(VirtualKey.PAUSE, 0x45, false)]
    public void SpecialKeys_MatchPhysicalKeyboard(VirtualKey key, int scanCode, bool isExtended)
    {
        Assert.AreEqual(scanCode, KeyMapper.GetScanCode(key, _layout));
        Assert.AreEqual(isExtended, KeyMapper.IsExtendedKey(key));
    }

    [TestMethod]
    [DataRow('a', false, false)]
    [DataRow('A', false, true)]
    [DataRow('a', true, true)]
    [DataRow('A', true, false)]
    [DataRow('1', true, false)]
    [DataRow('!', true, true)]
    [DataRow('$', false, true)]
    [DataRow(' ', false, false)]
    public void Keystroke_AccountsForShiftAndCapsLock(char character, bool isCapsLockOn, bool needsShift)
    {
        Assert.IsTrue(KeyMapper.TryGetKeystroke(character, _layout, isCapsLockOn, out _, out var actual));
        Assert.AreEqual(needsShift, actual);
    }

    [TestMethod]
    public void Keystroke_FailsForCharactersNotOnKeyboard()
    {
        Assert.IsFalse(KeyMapper.TryGetKeystroke('\u4F60', _layout, false, out _, out _));
    }
}
