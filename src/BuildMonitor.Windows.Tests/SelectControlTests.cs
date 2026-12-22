[TUnit.Core.Executors.STAThreadExecutor]
[NotInParallel(nameof(SelectControlTests))]
public class SelectControlTests
{
    const int keyDown = 0x0100;

    /// <summary>
    /// Down reaches the drop down rather than the form. An arrow is a dialog key unless the control
    /// says otherwise, so the form took Down to move the focus on to the next field, and the list
    /// it should have opened stayed shut.
    /// </summary>
    [Test]
    public async Task DownIsTheSelectsOwn()
    {
        using var form = new Form();
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new(-20000, -20000);
        var select = new SelectControl
        {
            Options = ["One", "Two"]
        };
        var next = new TextBox
        {
            Top = 40
        };
        form.Controls.Add(select);
        form.Controls.Add(next);
        form.Show();
        select.Focus();
        var message = System.Windows.Forms.Message.Create(select.Handle, keyDown, (IntPtr) Keys.Down, IntPtr.Zero);
        // False is left for the control's own key handling, where a dialog key returns true.
        await Assert.That(select.PreProcessMessage(ref message)).IsFalse();
        await Assert.That(select.Focused).IsTrue();
        await Assert.That(next.Focused).IsFalse();
    }
}
