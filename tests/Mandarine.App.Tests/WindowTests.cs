using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Mandarine.App.Views;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace Mandarine.App.Tests;

/// <summary>
/// Opens the real windows on a real PDF, on a WPF thread, and drives them: the regressions of 0.8 (text of a PDF not found,
/// undo not working, masks losing their text) were found by hand; these keep them from coming back.
/// </summary>
public sealed class WindowTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "mandarine-ui-" + Guid.NewGuid().ToString("N"));

    public WindowTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string MakePdf(string name, params string[] lines)
    {
        try
        {
            GlobalFontSettings.UseWindowsFontsUnderWindows = true;
        }
        catch (InvalidOperationException)
        {
        }

        var path = Path.Combine(_folder, name);
        using var document = new PdfDocument();
        var page = document.AddPage();
        using (var graphics = XGraphics.FromPdfPage(page))
        {
            var font = new XFont("Arial", 14);
            for (var i = 0; i < lines.Length; i++)
            {
                graphics.DrawString(lines[i], font, XBrushes.Black, 60, 100 + i * 40);
            }
        }

        document.Save(path);
        return path;
    }

    /// <summary>Runs <paramref name="test"/> on its own STA thread with a dispatcher; the window is shown, given time to load, then driven.</summary>
    private static void OnWpfThread(Func<Dispatcher, Task> test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                var done = new DispatcherFrame();
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await test(dispatcher);
                    }
                    catch (Exception ex)
                    {
                        failure = ex;
                    }
                    finally
                    {
                        done.Continue = false;
                    }
                });
                Dispatcher.PushFrame(done);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(90)), "the window test did not finish");
        if (failure is not null)
        {
            throw new Exception("UI test failed: " + failure.Message, failure);
        }
    }

    private static async Task<T> Ui<T>(Dispatcher dispatcher, Func<T> action) => await dispatcher.InvokeAsync(action);

    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    private static void Call(object owner, string name) =>
        owner.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(owner, null);

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var inner in Descendants<T>(child))
            {
                yield return inner;
            }
        }
    }

    [Fact]
    public void Text_editor_finds_the_lines_and_undo_brings_the_old_text_back()
    {
        var pdf = MakePdf("edit.pdf", "Quantité", "1.00");
        OnWpfThread(async dispatcher =>
        {
            var window = await Ui(dispatcher, () => new PdfEditorWindow(pdf));
            await Ui(dispatcher, () => { window.Show(); return 0; });
            await Task.Delay(2500); // page rendered, boxes built

            var boxes = await Ui(dispatcher, () => Descendants<TextBox>(window).Select(b => b.Text).ToList());
            Assert.Contains("1.00", boxes);

            // Change a line, as typing would.
            await Ui(dispatcher, () =>
            {
                Descendants<TextBox>(window).First(b => b.Text == "1.00").Text = "2.00";
                return 0;
            });
            Assert.Contains(" •", await Ui(dispatcher, () => window.Title)); // unsaved

            await Ui(dispatcher, () => { Call(window, "Undo"); return 0; });
            await Task.Delay(500);
            var after = await Ui(dispatcher, () => Descendants<TextBox>(window).Select(b => b.Text).ToList());
            Assert.Contains("1.00", after);
            Assert.DoesNotContain("2.00", after);

            // Not "unsaved" any more, or closing asks a question and waits for a click.
            await Ui(dispatcher, () =>
            {
                window.GetType().GetField("_dirty", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, false);
                window.Close();
                return 0;
            });
        });
    }

    [Fact]
    public void Blur_window_zones_can_be_undone_and_redone()
    {
        var pdf = MakePdf("mask.pdf", "Numéro secret 1234");
        OnWpfThread(async dispatcher =>
        {
            var window = await Ui(dispatcher, () => new PdfRedactWindow(pdf));
            await Ui(dispatcher, () => { window.Show(); return 0; });
            await Task.Delay(2500);

            var marks = Field<System.Collections.IDictionary>(window, "_marks");
            var zone = Type.GetType("Mandarine.App.Views.PdfRedactWindow+Zone, Mandarine")!;
            var make = Activator.CreateInstance(zone, new Rect(0.1, 0.1, 0.2, 0.05), false, false)!;
            await Ui(dispatcher, () =>
            {
                Call(window, "Remember");
                var list = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(zone))!;
                list.Add(make);
                marks[0] = list;
                return 0;
            });
            Assert.Equal(1, await Ui(dispatcher, () => ((System.Collections.IList)marks[0]!).Count));

            await Ui(dispatcher, () => { Call(window, "Undo"); return 0; });
            Assert.Empty(await Ui(dispatcher, () => marks.Keys.Cast<object>().Where(k => ((System.Collections.IList)marks[k]!).Count > 0).ToList()));

            await Ui(dispatcher, () => { Call(window, "Redo"); return 0; });
            Assert.Equal(1, await Ui(dispatcher, () => ((System.Collections.IList)marks[0]!).Count));

            await Ui(dispatcher, () => { window.Close(); return 0; });
        });
    }
}
