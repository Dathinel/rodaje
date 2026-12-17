using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Rodaje.App.Services;
using Rodaje.App.Services.Crashes;
using Rodaje.App.Shell;
using Rodaje.Core.Editing;
using Rodaje.Engine.Offline;
using Rodaje.Export;
using Rodaje.Media.Export;

namespace Rodaje.App.Views.Export;

internal sealed partial class ExportView
{
    private void OnReviewClick(object sender, RoutedEventArgs e) => UiTask.Run(ReviewAsync());

    private async Task ReviewAsync()
    {
        if (_model is not { } model || XamlRoot is null || DialogGate.IsOpen)
        {
            return;
        }

        EditorSession session = _services.Session;
        string sequenceId = session.SequenceId;
        string? projectFile = session.FilePath;
        var project = session.Project;
        var request = new ExportRequest(project.Clone(), sequenceId, model.OutputPath, model.Settings, model.Ranges[model.RangeIndex].Range)
        {
            ProjectDirectory = projectFile is null ? null : Path.GetDirectoryName(projectFile),
        };
        var review = new ReviewDialog(XamlRoot, model.Ranges[model.RangeIndex].Label);
        session.ProjectEdited += Invalidate;
        session.ProjectOpened += Invalidate;
        ReviewFinding? finding;
        try
        {
            finding = await review.ShowAsync(request);
        }
        finally
        {
            session.ProjectEdited -= Invalidate;
            session.ProjectOpened -= Invalidate;
        }

        if (finding is null || !ReferenceEquals(model, _model) || !ReferenceEquals(project, session.Project)
            || session.SequenceId != sequenceId || session.FilePath != projectFile || !IsLoaded)
        {
            return;
        }

        RememberExportDraft();
        CloseRequested?.Invoke(this, EventArgs.Empty);
        session.ShowProgram();
        session.Pause();
        if (finding.ClipId is { } id)
        {
            int separator = id.IndexOf(CompoundOps.IdSeparator);
            string parent = separator > 0 && session.Sequence.FindClip(id) is null ? id[..separator] : id;
            if (session.Sequence.FindClip(parent) is not null)
            {
                session.Select([parent]);
            }
        }
        else
        {
            session.ClearSelection();
        }

        session.Seek(finding.Start);

        void Invalidate(object? sender, EventArgs e) => review.Invalidate();
    }

    /// <summary>Solo existe al pedir la revisión. Cerrar, saltar o cambiar de proyecto cancela el trabajo.</summary>
    internal sealed class ReviewDialog
    {
        private const int PageSize = 6;

        private readonly ContentDialog _dialog;
        private readonly TextBlock _summary = Label("Buscando archivos, huecos y subtítulos…");
        private readonly TextBlock _audio = Label("");
        private readonly ProgressBar _progress = new() { Maximum = 1, IsIndeterminate = true };
        private readonly StackPanel _list = new() { Spacing = 12 };
        private readonly ScrollViewer _scroll;
        private readonly StackPanel _pages = new() { Orientation = Orientation.Horizontal, Spacing = 12, Visibility = Visibility.Collapsed };
        private readonly TextBlock _pageLabel = Label("");
        private readonly Button _back = new() { Content = "Anterior" };
        private readonly Button _next = new() { Content = "Siguiente" };
        private CancellationTokenSource? _stop;
        private ReviewFinding? _chosen;
        private ExportReview? _result;
        private int _offset;
        private bool _invalid;

        public ReviewDialog(XamlRoot root, string range)
        {
            _scroll = new ScrollViewer
            {
                Content = _list, MaxHeight = 240, HorizontalScrollMode = ScrollMode.Disabled,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            _pages.Children.Add(_back);
            _pages.Children.Add(_pageLabel);
            _pages.Children.Add(_next);
            _pageLabel.VerticalAlignment = VerticalAlignment.Center;
            _back.Click += (_, _) => ShowPage(_offset - PageSize);
            _next.Click += (_, _) => ShowPage(_offset + PageSize);
            AutomationProperties.SetAutomationId(_summary, "ExportReviewSummary");
            AutomationProperties.SetLiveSetting(_summary, AutomationLiveSetting.Polite);
            AutomationProperties.SetAutomationId(_audio, "ExportReviewAudio");
            AutomationProperties.SetName(_progress, "Avance de la revisión");
            var panel = new StackPanel { Spacing = 10, Width = Math.Clamp(root.Size.Width - 96, 220, 420) };
            panel.Children.Add(Label(range));
            panel.Children.Add(_summary);
            panel.Children.Add(_audio);
            panel.Children.Add(_progress);
            panel.Children.Add(_scroll);
            panel.Children.Add(_pages);
            _dialog = new ContentDialog
            {
                XamlRoot = root, Title = "Revisión de la exportación", Content = panel,
                CloseButtonText = "Volver a exportar", DefaultButton = ContentDialogButton.Close,
            };
        }

        public void Invalidate()
        {
            _invalid = true;
            _chosen = null;
            _stop?.Cancel();
            _summary.Text = "El proyecto cambió. Cierra y vuelve a revisar el rango actualizado.";
            _progress.Visibility = _pages.Visibility = _scroll.Visibility = _audio.Visibility = Visibility.Collapsed;
        }

        public async Task<ReviewFinding?> ShowAsync(ExportRequest request)
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            _stop = stop;
            try
            {
                Task<ContentDialogResult?> shown = DialogGate.ShowAsync(_dialog);
                if (!shown.IsCompleted)
                {
                    Task work = ScanAsync(request, stop.Token);
                    await shown;
                    stop.Cancel();
                    await work;
                }

                return _invalid ? null : _chosen;
            }
            finally
            {
                _stop = null;
            }
        }

        private async Task ScanAsync(ExportRequest request, CancellationToken ct)
        {
            try
            {
                ExportReview review = await Task.Run(() => ExportReview.Analyze(request, ct), ct).WaitAsync(ct);
                ct.ThrowIfCancellationRequested();
                _result = review;
                ShowPage(0);
                if (!review.CanMeasureAudio)
                {
                    _audio.Text = review.MissingAudio ? "Falta audio. Vuelve a vincularlo antes de medir el pico."
                        : request.Settings.Audio is null ? "Salida sin audio." : "Sin clips de audio activos en el rango.";
                    return;
                }

                _audio.Text = "Midiendo el pico de la mezcla… Puedes cerrar para detener la revisión.";
                _progress.IsIndeterminate = false;
                var progress = new Progress<double>(p =>
                {
                    if (!ct.IsCancellationRequested)
                    {
                        _progress.Value = p;
                    }
                });
                MixPeakMeasurement peak = await Task.Run(() => OfflineAudio.MeasureMixPeak(request.Project, request.SequenceId,
                    request.ProjectDirectory, review.Range.Start, review.Range.End, progress, ct), ct).WaitAsync(ct);
                ct.ThrowIfCancellationRequested();
                _audio.Text = $"Pico de la mezcla estéreo antes de la protección final y la normalización · {ExportReview.PeakText(peak)}";
                review.IncludePeak(peak);
                ShowPage(_offset);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                if (!_invalid && _dialog.IsLoaded)
                {
                    _audio.Text = "Revisión interrumpida. Para medir menos material, elige un rango más corto.";
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException
                or ExportException or DllNotFoundException or KeyNotFoundException)
            {
                TextBlock note = _result is null ? _summary : _audio;
                note.Text = (_result is null ? "Revisión incompleta. " : "No se pudo medir el pico. ") + ex.Message;
            }
            finally
            {
                _progress.Visibility = Visibility.Collapsed;
            }
        }

        private void ShowPage(int offset)
        {
            if (_result is not { } review || _invalid)
            {
                return;
            }

            int total = review.Findings.Count;
            _summary.Text = total switch
            {
                0 => "Sin avisos de imagen o archivos en este rango.",
                1 => "Un aviso. Elige su tiempo para volver a la línea de tiempo.",
                _ => $"{total} avisos. Elige un tiempo para revisar el montaje.",
            };
            if (review.Unmeasured > 0)
            {
                _summary.Text += $" Subtítulos sin medir por tipografía o estilo especial · {review.Unmeasured}.";
            }

            _offset = Math.Clamp(offset, 0, Math.Max(0, total - 1));
            int end = Math.Min(_offset + PageSize, total);
            _list.Children.Clear();
            for (int i = _offset; i < end; i++)
            {
                ReviewFinding finding = review.Findings[i];
                var row = new StackPanel { Spacing = 2 };
                var link = new HyperlinkButton { Content = finding.Interval, Padding = new Thickness(0, 2, 0, 2) };
                AutomationProperties.SetAutomationId(link, $"ExportReviewJump{i}");
                AutomationProperties.SetName(link, $"Ir a {finding.Interval}. {finding.Title}. {finding.Advice}");
                link.Click += (_, _) =>
                {
                    _chosen = finding;
                    _dialog.Hide();
                };
                row.Children.Add(Label(finding.Title));
                row.Children.Add(link);
                row.Children.Add(Label(finding.Advice));
                _list.Children.Add(row);
            }

            _scroll.Visibility = total > 0 ? Visibility.Visible : Visibility.Collapsed;
            _scroll.ChangeView(null, 0, null, true);
            _pages.Visibility = total > PageSize ? Visibility.Visible : Visibility.Collapsed;
            _pageLabel.Text = $"{_offset + 1}–{end} de {total}";
            _back.IsEnabled = _offset > 0;
            _next.IsEnabled = end < total;
        }

        private static TextBlock Label(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None };
    }
}
