using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using X = Microsoft.UI.Xaml.Controls;

namespace RouterTray;

internal sealed partial class FirstRunSetupForm
{
    internal enum TransitionAction { Continue, RefreshDestination, AnimateResult, Finish }

    // Keep the original pair of pages in the same coordinate system across any number
    // of reversals. Progress is local to the remaining part of the journey.
    internal readonly record struct StepTravel(double Start, bool Reversed)
    {
        private double End => Reversed ? 0 : 1;
        public int Duration => (int)Math.Round(Math.Abs(End - Start) * StepTransitionFrame.Duration);
        public double Phase(double progress) => double.Lerp(Start, End, Math.Clamp(progress, 0, 1));
        public StepTravel Reverse(double progress) => new(Phase(progress), !Reversed);
        public bool IsReturnTo(int from, int to, int step) => step == (Reversed ? to : from);
    }

    internal readonly record struct StepTransitionFrame(double Milliseconds, int Distance)
    {
        public const int Duration = 300;

        // A short exit and a longer deceleration into the new page. Keep text on whole pixels.
        private double Exit => Math.Clamp(Milliseconds / (Duration * .5), 0, 1);
        private double Enter => Math.Clamp((Milliseconds - Duration * .25) / (Duration * .75), 0, 1);
        public int OutgoingX => (int)Math.Round(-Distance * .65 * Exit * Exit);
        public int IncomingX => (int)Math.Round(Distance * Math.Pow(1 - Enter, 3));
        public float OutgoingOpacity => 1 - Smooth(Exit);
        public float IncomingOpacity => Smooth(Math.Min(1, Enter * 1.5));

        public TransitionAction Next(bool resultPending, bool destinationShown)
        {
            if (resultPending && !destinationShown)
            {
                return TransitionAction.RefreshDestination;
            }

            if (Milliseconds < Duration)
            {
                return TransitionAction.Continue;
            }

            return resultPending ? TransitionAction.AnimateResult : TransitionAction.Finish;
        }

        private static float Smooth(double t) => (float)(t * t * (3 - 2 * t));
    }

    // A position of 1.5 is halfway from the second badge to the third. Traversing the
    // same intervals backwards also undoes the check and restores the original number.
    internal readonly record struct StepRailFrame(float Position)
    {
        public int ActiveStep => (int)MathF.Round(Position);
        public float Connector(int index) => Ease(Position - index, .10f, .92f);
        public float Badge(int index) => Ease(Position - index, -.37f, 0);
        public float Number(int index) => 1 - Ease(Position - index, 0, .20f);
        public float Check(int index) => Ease(Position - index, .20f, .69f);

        private static float Ease(float position, float start, float end)
        {
            var t = Math.Clamp((position - start) / (end - start), 0, 1);
            return t * t * (3 - 2 * t);
        }
    }

    private static bool MotionEnabled => !SystemInformation.HighContrast;
    private readonly StepBadge[] _rail;
    private readonly DispatcherQueueTimer _frameTimer;
    private int _fromStep;
    private int _toStep;
    private StepTravel _travel;
    private double _progress;
    private long _started;
    private bool _moving;
    private bool _reviewUpdatePending;

    private StepBadge[] CreateStepRail()
    {
        Find<X.TextBlock>("AppName").Text = UiText.AppName;
        Find<X.TextBlock>("Caption").Text = _isAddingProfile
            ? UiText.SetupAddProfileSidebarCaption : UiText.SetupSidebarCaption;
        var names = new[] { UiText.SetupStepWelcome, UiText.SettingsConnectionSection, UiText.SetupStepFinish };
        var steps = Find<X.StackPanel>("Steps");
        var template = (DataTemplate)_root.Resources["SetupStep"];
        var rail = new StepBadge[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            var item = (X.Grid)template.LoadContent();
            steps.Children.Add(item);
            rail[i] = new StepBadge(item, i, names[i]);
        }
        return rail;
    }

    private sealed class StepBadge
    {
        private readonly X.Grid _badge;
        private readonly X.TextBlock _label;
        private readonly X.TextBlock _number;
        private readonly X.TextBlock _pending;
        private readonly X.Border _fill;
        private readonly Line _down;
        private readonly Line _up;
        private readonly int _index;

        public StepBadge(X.Grid item, int index, string name)
        {
            _index = index;
            _badge = (X.Grid)item.FindName("Badge");
            _label = (X.TextBlock)item.FindName("StepLabel");
            _number = (X.TextBlock)item.FindName("Number");
            _pending = (X.TextBlock)item.FindName("PendingNumber");
            _fill = (X.Border)item.FindName("Fill");
            _down = (Line)item.FindName("Down");
            _up = (Line)item.FindName("Up");
            _label.Text = name;
            _number.Text = _pending.Text = (index + 1).ToString();
            Show((X.Grid)item.FindName("Track"), index < FinishStep);
        }

        public void Render(StepRailFrame frame)
        {
            _label.FontWeight = _index == frame.ActiveStep ? Microsoft.UI.Text.FontWeights.SemiBold :
                Microsoft.UI.Text.FontWeights.Normal;
            _label.Opacity = _index <= frame.ActiveStep ? 1 : .68;
            _fill.Height = 24 * frame.Connector(_index);
            _badge.Opacity = frame.Badge(_index);
            _pending.Opacity = 1 - _badge.Opacity;
            _number.Opacity = frame.Number(_index);

            var check = frame.Check(_index);
            var first = Math.Min(1, check * 3);
            var second = Math.Max(0, (check * 3 - 1) / 2);
            _down.Opacity = first > 0 ? 1 : 0;
            _down.X2 = 8 + 5 * first;
            _down.Y2 = 15 + 5 * first;
            _up.Opacity = second > 0 ? 1 : 0;
            _up.X2 = 13 + 10 * second;
            _up.Y2 = 20 - 10 * second;
        }
    }

    private void TransitionTo(int previous, int next)
    {
        _reviewUpdatePending = false;
        if (previous == next || !_root.IsLoaded || !MotionEnabled)
        {
            FinishTransition();
            return;
        }

        // Keep both live pages on the same timeline. A fast Back retraces the exact
        // frame on screen, including the check marks and connector on the side rail.
        if (_moving && _travel.IsReturnTo(_fromStep, _toStep, next))
        {
            _travel = _travel.Reverse(_progress);
        }
        else
        {
            _fromStep = previous;
            _toStep = next;
            _travel = default;
        }

        if (_travel.Duration == 0)
        {
            FinishTransition();
            return;
        }

        for (var i = 0; i < _pages.Length; i++)
        {
            Show(_pages[i], i == previous || i == next);
            _pages[i].IsHitTestVisible = i == next;
        }
        ActivatePage();
        _started = Stopwatch.GetTimestamp();
        DrawTransition(0);
        if (!_moving)
        {
            _moving = true;
            _frameTimer.Tick += OnTransitionFrame;
            _frameTimer.Start();
        }
    }

    private void OnTransitionFrame(DispatcherQueueTimer sender, object args)
    {
        var progress = Stopwatch.GetElapsedTime(_started).TotalMilliseconds / _travel.Duration;
        var timeline = new StepTransitionFrame(progress * StepTransitionFrame.Duration, 0);
        var action = timeline.Next(_reviewUpdatePending, _pages[_currentStep].Opacity > 0);
        if (action == TransitionAction.RefreshDestination)
        {
            // An early reply is part of the first visible frame of the review.
            _reviewUpdatePending = false;
            UpdateReviewState(CurrentDeviceStepState);
        }
        if (progress < 1)
        {
            DrawTransition(progress);
            return;
        }

        FinishTransition();
        if (action == TransitionAction.AnimateResult)
        {
            // Coalesce registration and policy responses received during the slide.
            _reviewUpdatePending = false;
            UpdateDeviceControls();
        }
        else
        {
            UpdateNavigationState();
            if (_currentStep == FinishStep) FocusReviewAction();
            else if (_root.XamlRoot is { } root && ReferenceEquals(FocusManager.GetFocusedElement(root), _pages[_currentStep]))
                FocusNavigation();
        }
    }

    private void DrawTransition(double progress)
    {
        _progress = progress;
        var phase = _travel.Phase(progress);
        var frame = new StepTransitionFrame(phase * StepTransitionFrame.Duration, _toStep > _fromStep ? 24 : -24);
        SetPageFrame(_pages[_fromStep], frame.OutgoingX, frame.OutgoingOpacity);
        SetPageFrame(_pages[_toStep], frame.IncomingX, frame.IncomingOpacity);
        var position = float.Lerp(_fromStep, _toStep, (float)phase);
        foreach (var badge in _rail) badge.Render(new StepRailFrame(position));
    }

    private static void SetPageFrame(X.ScrollViewer page, int offset, double opacity)
    {
        ((TranslateTransform)page.RenderTransform).X = offset;
        page.Opacity = opacity;
    }

    private void StopTransition()
    {
        if (!_moving) return;
        _frameTimer.Stop();
        _frameTimer.Tick -= OnTransitionFrame;
        _moving = false;
    }

    private void FinishTransition()
    {
        StopTransition();
        for (var i = 0; i < _pages.Length; i++)
        {
            Show(_pages[i], i == _currentStep);
            _pages[i].IsHitTestVisible = i == _currentStep;
            SetPageFrame(_pages[i], 0, 1);
        }
        foreach (var badge in _rail) badge.Render(new StepRailFrame(_currentStep));
        if (_root.IsLoaded) ActivatePage();
    }

    // Local changes use the compositor, independent of the page and rail. An update
    // before the page becomes visible is already included in the incoming frame.
    private void AnimateIn(FrameworkElement element, int duration = 165, double offset = 0)
    {
        if (!MotionEnabled || !_root.IsLoaded || _disposed || duration <= 0 ||
            (_moving && _pages[_currentStep].Opacity == 0)) return;

        var visual = ElementCompositionPreview.GetElementVisual(element);
        var animation = visual.Compositor.CreateScalarKeyFrameAnimation();
        animation.Duration = TimeSpan.FromMilliseconds(duration);
        animation.InsertKeyFrame(0, 0);
        animation.InsertKeyFrame(1, 1);
        visual.StartAnimation("Opacity", animation);

        if (offset == 0) return;
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        animation.InsertKeyFrame(0, (float)offset);
        animation.InsertKeyFrame(1, 0);
        visual.StartAnimation("Translation.X", animation);
    }
}
