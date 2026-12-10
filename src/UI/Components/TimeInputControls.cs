using System;
using System.Globalization;
using Godot;

namespace RewardPredictorMod;

public static class DateTimeInputHelper
{
    private static readonly string[] AcceptedDateFormats =
    {
        "yyyy/MM/dd",
        "yyyy/M/d",
        "yyyy-MM-dd",
        "yyyy-M-d"
    };

    public static bool TryParseDate(string input, out DateTime date)
    {
        string normalized = (input ?? string.Empty).Trim();
        return DateTime.TryParseExact(
            normalized,
            AcceptedDateFormats,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out date);
    }

    public static int To24Hour(int hour12OrZero, bool isPm)
    {
        int normalized = Math.Clamp(hour12OrZero, 0, 12) % 12;
        return isPm ? normalized + 12 : normalized;
    }

    public static (int Hour12, bool IsPm) From24Hour(int hour24)
    {
        bool isPm = hour24 >= 12;
        int hour12 = hour24 % 12;
        if (hour12 == 0) hour12 = 12;
        return (hour12, isPm);
    }

    public static string FormatJapaneseDisplay(long unixSeconds)
    {
        if (unixSeconds <= 0) return "未設定";
        try
        {
            DateTime local = DateTimeOffset.FromUnixTimeSeconds(unixSeconds).ToLocalTime().DateTime;
            (int hour12, bool isPm) = From24Hour(local.Hour);
            string ampm = isPm ? "午後" : "午前";
            return $"{local:yyyy/MM/dd} {hour12}時{local.Minute:D2}分 {ampm}";
        }
        catch
        {
            return unixSeconds.ToString(CultureInfo.InvariantCulture);
        }
    }

    public static string FormatDuration(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0)
        {
            seconds = 0;
        }

        var ts = TimeSpan.FromSeconds(Math.Floor(seconds));
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2}"
            : $"{ts.Minutes:D2}:{ts.Seconds:D2}";
    }
}

public sealed class StartTimeEditorControl
{
    private readonly VBoxContainer _root;
    private readonly LineEdit _dateInput;
    private readonly SpinBox _hourSpinBox;
    private readonly SpinBox _minuteSpinBox;
    private readonly OptionButton _ampmOption;
    private readonly Label _previewLabel;

    private bool _hasOriginal;
    private long _originalUnixSeconds;
    private string _originalDateText = string.Empty;
    private int _originalHour;
    private int _originalMinute;
    private bool _originalIsPm;

    public Control Root => _root;

    public StartTimeEditorControl()
    {
        _root = new VBoxContainer();
        _root.AddThemeConstantOverride("separation", 4);

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);

        _dateInput = new LineEdit
        {
            CustomMinimumSize = new Vector2(130, 32),
            PlaceholderText = "yyyy/mm/dd"
        };
        _dateInput.AddThemeFontSizeOverride("font_size", 14);
        _dateInput.TextChanged += _ => UpdatePreview();

        var ofLabel = new Label
        {
            Text = "の",
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        ofLabel.AddThemeFontSizeOverride("font_size", 14);

        _hourSpinBox = new SpinBox
        {
            MinValue = 0,
            MaxValue = 12,
            Step = 1,
            Rounded = true,
            CustomMinimumSize = new Vector2(72, 32)
        };
        _hourSpinBox.ValueChanged += _ => UpdatePreview();

        var hourLabel = new Label
        {
            Text = "時",
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        hourLabel.AddThemeFontSizeOverride("font_size", 14);

        _minuteSpinBox = new SpinBox
        {
            MinValue = 0,
            MaxValue = 59,
            Step = 1,
            Rounded = true,
            CustomMinimumSize = new Vector2(72, 32)
        };
        _minuteSpinBox.ValueChanged += _ => UpdatePreview();

        var minuteLabel = new Label
        {
            Text = "分",
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        minuteLabel.AddThemeFontSizeOverride("font_size", 14);

        _ampmOption = new OptionButton
        {
            CustomMinimumSize = new Vector2(84, 32)
        };
        _ampmOption.AddThemeFontSizeOverride("font_size", 14);
        _ampmOption.AddItem("午前", 0);
        _ampmOption.AddItem("午後", 1);
        _ampmOption.ItemSelected += _ => UpdatePreview();

        row.AddChild(_dateInput);
        row.AddChild(ofLabel);
        row.AddChild(_hourSpinBox);
        row.AddChild(hourLabel);
        row.AddChild(_minuteSpinBox);
        row.AddChild(minuteLabel);
        row.AddChild(_ampmOption);

        _previewLabel = new Label
        {
            Text = string.Empty
        };
        _previewLabel.AddThemeFontSizeOverride("font_size", 12);
        _previewLabel.AddThemeColorOverride("font_color", new Color(0.70f, 0.80f, 0.90f));

        _root.AddChild(row);
        _root.AddChild(_previewLabel);

        SetFromUnixSeconds(DateTimeOffset.Now.ToUnixTimeSeconds());
    }

    public void SetFromUnixSeconds(long unixSeconds)
    {
        if (unixSeconds <= 0)
        {
            _hasOriginal = false;
            DateTime nowLocal = DateTime.Now;
            ApplyDateTime(nowLocal);
            return;
        }

        DateTime local = DateTimeOffset.FromUnixTimeSeconds(unixSeconds).ToLocalTime().DateTime;
        ApplyDateTime(local);

        _hasOriginal = true;
        _originalUnixSeconds = unixSeconds;
        _originalDateText = _dateInput.Text.Trim();
        _originalHour = (int)Math.Round(_hourSpinBox.Value);
        _originalMinute = (int)Math.Round(_minuteSpinBox.Value);
        _originalIsPm = _ampmOption.Selected == 1;
    }

    public bool TryGetUnixSeconds(out long unixSeconds, out string error, bool commitInputs = true)
    {
        unixSeconds = 0;
        error = string.Empty;

        string dateText = _dateInput.Text.Trim();
        if (!DateTimeInputHelper.TryParseDate(dateText, out DateTime datePart))
        {
            error = "エラー: 日付は yyyy/mm/dd 形式で入力してください（例: 2026/12/09）。";
            return false;
        }

        if (commitInputs)
        {
            _hourSpinBox.Apply();
            _minuteSpinBox.Apply();
        }

        int hour = (int)Math.Round(_hourSpinBox.Value);
        int minute = (int)Math.Round(_minuteSpinBox.Value);
        bool isPm = _ampmOption.Selected == 1;

        if (_hasOriginal &&
            string.Equals(dateText, _originalDateText, StringComparison.Ordinal) &&
            hour == _originalHour &&
            minute == _originalMinute &&
            isPm == _originalIsPm)
        {
            unixSeconds = _originalUnixSeconds;
            return true;
        }

        int hour24 = DateTimeInputHelper.To24Hour(hour, isPm);
        try
        {
            var localDateTime = new DateTime(datePart.Year, datePart.Month, datePart.Day, hour24, minute, 0, DateTimeKind.Local);
            long candidate = new DateTimeOffset(localDateTime).ToUnixTimeSeconds();
            if (candidate < 0)
            {
                error = "エラー: 1970/01/01 以降の日時を指定してください。";
                return false;
            }

            unixSeconds = candidate;
            return true;
        }
        catch (Exception ex)
        {
            error = $"エラー: 有効な日時ではありません ({ex.Message})。";
            return false;
        }
    }

    public void SetEditable(bool editable)
    {
        _dateInput.Editable = editable;
        _hourSpinBox.Editable = editable;
        _minuteSpinBox.Editable = editable;
        _ampmOption.Disabled = !editable;
    }

    private void ApplyDateTime(DateTime local)
    {
        (int hour12, bool isPm) = DateTimeInputHelper.From24Hour(local.Hour);
        _dateInput.Text = local.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
        _hourSpinBox.Value = hour12;
        _minuteSpinBox.Value = local.Minute;
        _ampmOption.Selected = isPm ? 1 : 0;
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        if (TryGetUnixSeconds(out long unixSeconds, out string error, commitInputs: false))
        {
            DateTime local = DateTimeOffset.FromUnixTimeSeconds(unixSeconds).ToLocalTime().DateTime;
            _previewLabel.Text = $"プレビュー: {DateTimeInputHelper.FormatJapaneseDisplay(unixSeconds)}（24時間表記: {local:yyyy/MM/dd HH:mm}）";
            _previewLabel.AddThemeColorOverride("font_color", new Color(0.70f, 0.80f, 0.90f));
        }
        else
        {
            _previewLabel.Text = error;
            _previewLabel.AddThemeColorOverride("font_color", new Color(0.95f, 0.55f, 0.40f));
        }
    }
}

public sealed class DurationEditorControl
{
    private readonly HBoxContainer _row;
    private readonly SpinBox _hoursSpinBox;
    private readonly SpinBox _minutesSpinBox;
    private readonly SpinBox _secondsSpinBox;

    private bool _hasOriginal;
    private float _originalSeconds;
    private int _origH;
    private int _origM;
    private int _origS;

    public Control Root => _row;

    public DurationEditorControl()
    {
        _row = new HBoxContainer();
        _row.AddThemeConstantOverride("separation", 8);

        _hoursSpinBox = new SpinBox
        {
            MinValue = 0,
            MaxValue = 999,
            Step = 1,
            Rounded = true,
            CustomMinimumSize = new Vector2(76, 32)
        };
        var hoursLabel = new Label
        {
            Text = "時間",
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        hoursLabel.AddThemeFontSizeOverride("font_size", 14);

        _minutesSpinBox = new SpinBox
        {
            MinValue = 0,
            MaxValue = 59,
            Step = 1,
            Rounded = true,
            CustomMinimumSize = new Vector2(72, 32)
        };
        var minutesLabel = new Label
        {
            Text = "分",
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        minutesLabel.AddThemeFontSizeOverride("font_size", 14);

        _secondsSpinBox = new SpinBox
        {
            MinValue = 0,
            MaxValue = 59,
            Step = 1,
            Rounded = true,
            CustomMinimumSize = new Vector2(72, 32)
        };
        var secondsLabel = new Label
        {
            Text = "秒",
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        secondsLabel.AddThemeFontSizeOverride("font_size", 14);

        _row.AddChild(_hoursSpinBox);
        _row.AddChild(hoursLabel);
        _row.AddChild(_minutesSpinBox);
        _row.AddChild(minutesLabel);
        _row.AddChild(_secondsSpinBox);
        _row.AddChild(secondsLabel);
    }

    public void SetFromSeconds(float totalSeconds)
    {
        if (float.IsNaN(totalSeconds) || float.IsInfinity(totalSeconds) || totalSeconds < 0f)
        {
            totalSeconds = 0f;
        }

        int wholeSeconds = (int)Math.Floor(totalSeconds);
        int h = Math.Clamp(wholeSeconds / 3600, 0, 999);
        int m = (wholeSeconds % 3600) / 60;
        int s = wholeSeconds % 60;

        _hoursSpinBox.Value = h;
        _minutesSpinBox.Value = m;
        _secondsSpinBox.Value = s;

        _hasOriginal = true;
        _originalSeconds = totalSeconds;
        _origH = h;
        _origM = m;
        _origS = s;
    }

    public float GetTotalSecondsFloat()
    {
        _hoursSpinBox.Apply();
        _minutesSpinBox.Apply();
        _secondsSpinBox.Apply();

        int h = (int)Math.Round(_hoursSpinBox.Value);
        int m = (int)Math.Round(_minutesSpinBox.Value);
        int s = (int)Math.Round(_secondsSpinBox.Value);

        if (_hasOriginal && h == _origH && m == _origM && s == _origS)
        {
            return _originalSeconds;
        }

        return h * 3600f + m * 60f + s;
    }

    public long GetTotalSecondsLong()
    {
        _hoursSpinBox.Apply();
        _minutesSpinBox.Apply();
        _secondsSpinBox.Apply();

        int h = (int)Math.Round(_hoursSpinBox.Value);
        int m = (int)Math.Round(_minutesSpinBox.Value);
        int s = (int)Math.Round(_secondsSpinBox.Value);
        return h * 3600L + m * 60L + s;
    }

    public void SetEditable(bool editable)
    {
        _hoursSpinBox.Editable = editable;
        _minutesSpinBox.Editable = editable;
        _secondsSpinBox.Editable = editable;
    }
}
