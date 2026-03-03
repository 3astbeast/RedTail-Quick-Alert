#region Using declarations
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml.Serialization;
using NinjaTrader.Cbi;
using NinjaTrader.Core;
using NinjaTrader.Data;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Chart;
using NinjaTrader.Gui.Tools;
using NinjaTrader.NinjaScript;
using NinjaTrader.NinjaScript.DrawingTools;
#endregion

namespace NinjaTrader.NinjaScript.Indicators
{
    public class RedTailQuickAlert : Indicator
    {
        #region Private Variables

        private class AlertLevel
        {
            public double    Price;
            public string    Tag;
            public bool      IsAbove;
            public bool      Triggered;
            public bool      IsPersistent;
            public DateTime  CreatedTime;
            public string    AlertType;
        }

        private List<AlertLevel>  alertLevels;
        private int               alertCounter;
        private double            mousePrice;
        private double            mouseY;
        private double            mouseX;
        private string            statusText;
        private DateTime          statusExpiry;
        private double            nearestAlertPrice;
        private double            lastNearestAlertPrice;
        private bool              mouseNearAlert;

        // Remove button hit area
        private SharpDX.RectangleF  removeBtnRect;
        private SharpDX.RectangleF  prevRemoveBtnRect;
        private bool                mouseOverRemoveBtn;

        // Edit button hit area
        private SharpDX.RectangleF  editBtnRect;
        private SharpDX.RectangleF  prevEditBtnRect;
        private bool                mouseOverEditBtn;

        private const double PROXIMITY_TICKS = 10;

        // Debug
        private int debugTickCounter;
        private DateTime lastDebugTime;

        // Stored panel info for price<->pixel conversion outside OnRender
        private double cachedPanelMax;
        private double cachedPanelMin;
        private double cachedPanelH;
        private double cachedPanelRange;
        private bool   hasCachedPanel;

        #endregion

        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Description                 = "RedTail Quick Alert - Hover at a price and press hotkey to set an alert. Click the X button on an alert line to remove it.";
                Name                        = "RedTail Quick Alert";
                Calculate                   = Calculate.OnEachTick;
                IsOverlay                   = true;
                DisplayInDataBox            = false;
                DrawOnPricePanel            = true;
                IsSuspendedWhileInactive    = false;

                // Hotkeys as strings
                AlertHotkeyLetter           = "A";
                HotkeyModifier              = ModifierKey.Ctrl;
                RemoveAllHotkeyLetter       = "Delete";
                RemoveAllModifier           = ModifierKey.CtrlShift;

                AlertTriggerType            = AlertTriggerMode.Cross;
                PersistentAlerts            = false;
                AlertSoundFile              = "Alert1.wav";
                ShowPopup                   = true;

                AlertLineColor              = Brushes.Yellow;
                TriggeredLineColor          = Brushes.Gray;
                AlertLineStyle              = DashStyleHelper.Dash;
                AlertLineWidth              = 1;
                AlertLabelFontSize          = 12;
                ShowPriceLabel              = true;

                CrosshairHighlightColor     = Brushes.Cyan;
                ShowCrosshairPreview        = true;
                DebugMode                   = false;
            }
            else if (State == State.Configure)
            {
            }
            else if (State == State.DataLoaded)
            {
                alertLevels         = new List<AlertLevel>();
                alertCounter        = 0;
                mousePrice          = 0;
                statusText          = "";
                statusExpiry        = DateTime.MinValue;
                nearestAlertPrice   = 0;
                lastNearestAlertPrice = 0;
                mouseNearAlert      = false;
                removeBtnRect       = new SharpDX.RectangleF(0, 0, 0, 0);
                prevRemoveBtnRect   = new SharpDX.RectangleF(0, 0, 0, 0);
                mouseOverRemoveBtn  = false;
                editBtnRect         = new SharpDX.RectangleF(0, 0, 0, 0);
                prevEditBtnRect     = new SharpDX.RectangleF(0, 0, 0, 0);
                mouseOverEditBtn    = false;

                if (ChartControl != null)
                {
                    ChartControl.Dispatcher.InvokeAsync(() =>
                    {
                        if (ChartPanel != null)
                        {
                            ChartPanel.KeyDown      += OnKeyDown;
                            ChartPanel.MouseMove    += OnMouseMove;
                            ChartPanel.MouseDown    += OnMouseDown;
                        }
                    });
                }
            }
            else if (State == State.Terminated)
            {
                if (ChartControl != null)
                {
                    ChartControl.Dispatcher.InvokeAsync(() =>
                    {
                        if (ChartPanel != null)
                        {
                            ChartPanel.KeyDown      -= OnKeyDown;
                            ChartPanel.MouseMove    -= OnMouseMove;
                            ChartPanel.MouseDown    -= OnMouseDown;
                        }
                    });
                }
            }
        }

        #region Event Handlers

        private Key ParseHotkeyString(string keyStr)
        {
            if (string.IsNullOrEmpty(keyStr)) return Key.None;

            keyStr = keyStr.Trim();

            // Single letter
            if (keyStr.Length == 1 && char.IsLetter(keyStr[0]))
            {
                Key result;
                if (Enum.TryParse(keyStr.ToUpper(), out result))
                    return result;
            }

            // Try direct parse for things like "Delete", "F1", "Space", etc.
            Key parsed;
            if (Enum.TryParse(keyStr, true, out parsed))
                return parsed;

            return Key.None;
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            try
            {
                bool ctrlHeld   = (Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) != 0;
                bool shiftHeld  = (Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) != 0;

                Key alertKey    = ParseHotkeyString(AlertHotkeyLetter);
                Key removeKey   = ParseHotkeyString(RemoveAllHotkeyLetter);

                // Set Alert hotkey
                if (alertKey != Key.None && e.Key == alertKey && IsModifierMatch(ctrlHeld, shiftHeld, HotkeyModifier))
                {
                    // Fresh price conversion from current mouseY using cached panel values
                    if (hasCachedPanel && mouseY > 0)
                    {
                        mousePrice = Instrument.MasterInstrument.RoundToTickSize(
                            PixelYToPrice(mouseY, cachedPanelMax, cachedPanelMin, cachedPanelH));
                    }

                    if (DebugMode)
                    {
                        Print("=== DEBUG Hotkey Pressed ===");
                        Print("  Key: " + e.Key + " | mousePrice: " + mousePrice + " | mouseY: " + mouseY);
                        Print("  panelRange: " + cachedPanelMin + " - " + cachedPanelMax + " | panelH: " + cachedPanelH);
                        Print("============================");
                    }
                    if (mousePrice > 0)
                    {
                        AddAlert(mousePrice);
                        e.Handled = true;
                    }
                }

                // Remove All hotkey
                if (removeKey != Key.None && e.Key == removeKey && IsModifierMatch(ctrlHeld, shiftHeld, RemoveAllModifier))
                {
                    RemoveAllAlerts();
                    e.Handled = true;
                }
            }
            catch (Exception ex)
            {
                Print("RedTailQuickAlert KeyDown error: " + ex.Message);
            }
        }

        private void OnMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
        {
            try
            {
                if (ChartControl == null || ChartPanel == null) return;

                System.Windows.Point point = e.GetPosition(ChartPanel);
                mouseY = point.Y;
                mouseX = point.X;

                // Convert price using cached panel values
                if (hasCachedPanel && mouseY > 0)
                {
                    mousePrice = Instrument.MasterInstrument.RoundToTickSize(
                        PixelYToPrice(mouseY, cachedPanelMax, cachedPanelMin, cachedPanelH));
                }

                ChartControl.InvalidateVisual();
                ForceRefresh();
            }
            catch { }
        }

        private void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            try
            {
                if (e.ChangedButton != MouseButton.Left) return;

                // Click the remove button — no modifier needed
                if (mouseOverRemoveBtn && nearestAlertPrice > 0)
                {
                    RemoveAlertAtPrice(nearestAlertPrice);
                    e.Handled = true;
                    return;
                }

                // Click the edit button — opens price input dialog
                if (mouseOverEditBtn && nearestAlertPrice > 0)
                {
                    double editPrice = nearestAlertPrice;
                    EditAlertPrice(editPrice);
                    e.Handled = true;
                    return;
                }
            }
            catch (Exception ex)
            {
                Print("RedTailQuickAlert MouseDown error: " + ex.Message);
            }
        }

        #endregion

        #region Alert Management

        private void AddAlert(double price)
        {
            double roundedPrice = Instrument.MasterInstrument.RoundToTickSize(price);

            foreach (var existing in alertLevels)
            {
                if (Math.Abs(existing.Price - roundedPrice) < TickSize * 0.5 && !existing.Triggered)
                {
                    SetStatus("Alert already exists at " + roundedPrice.ToString("F2"));
                    return;
                }
            }

            alertCounter++;
            string tag = "QA_" + alertCounter;

            bool isAbove = Close.Count > 0 && Close[0] < roundedPrice;

            string alertType;
            switch (AlertTriggerType)
            {
                case AlertTriggerMode.TouchFromAbove:
                    alertType = "TouchFromAbove";
                    break;
                case AlertTriggerMode.TouchFromBelow:
                    alertType = "TouchFromBelow";
                    break;
                default:
                    alertType = "Cross";
                    break;
            }

            alertLevels.Add(new AlertLevel
            {
                Price           = roundedPrice,
                Tag             = tag,
                IsAbove         = isAbove,
                Triggered       = false,
                IsPersistent    = PersistentAlerts,
                CreatedTime     = DateTime.Now,
                AlertType       = alertType
            });

            SetStatus("Alert SET at " + roundedPrice.ToString("F2") + " [" + alertType + "]");

            if (DebugMode)
            {
                Print("=== DEBUG AddAlert ===");
                Print("  mousePrice: " + mousePrice);
                Print("  mouseY pixel: " + mouseY);
                Print("  roundedPrice (stored): " + roundedPrice);
                Print("  TickSize: " + TickSize);
                Print("  Instrument: " + Instrument.FullName);
                Print("  Close[0]: " + (Close.Count > 0 ? Close[0].ToString() : "N/A"));
                Print("  Total active alerts: " + alertLevels.Count);
                Print("======================");
            }

            if (ShowPopup)
                Log("RedTail Quick Alert: Alert set at " + roundedPrice.ToString("F2"), LogLevel.Information);
        }

        private void RemoveAlertAtPrice(double price)
        {
            for (int i = alertLevels.Count - 1; i >= 0; i--)
            {
                if (Math.Abs(alertLevels[i].Price - price) < TickSize * 0.5)
                {
                    SetStatus("Alert REMOVED at " + alertLevels[i].Price.ToString("F2"));
                    alertLevels.RemoveAt(i);
                    break;
                }
            }
            ForceRefresh();
        }

        private void RemoveAllAlerts()
        {
            foreach (var alert in alertLevels)
            {
            }
            alertLevels.Clear();
            SetStatus("All alerts CLEARED");
            ForceRefresh();
        }

        private void EditAlertPrice(double currentPrice)
        {
            try
            {
                ChartControl.Dispatcher.InvokeAsync(() =>
                {
                    // Create a simple WPF input dialog
                    var window = new System.Windows.Window
                    {
                        Title               = "Edit Alert Price",
                        Width               = 300,
                        Height              = 140,
                        WindowStartupLocation = System.Windows.WindowStartupLocation.CenterScreen,
                        ResizeMode          = System.Windows.ResizeMode.NoResize,
                        WindowStyle         = System.Windows.WindowStyle.ToolWindow,
                        Topmost             = true
                    };

                    var stack = new System.Windows.Controls.StackPanel
                    {
                        Margin = new System.Windows.Thickness(12)
                    };

                    var label = new System.Windows.Controls.TextBlock
                    {
                        Text = "Enter new price:",
                        Margin = new System.Windows.Thickness(0, 0, 0, 6),
                        FontSize = 13
                    };

                    string formatPrice = Instrument.MasterInstrument.FormatPrice(currentPrice);
                    var textBox = new System.Windows.Controls.TextBox
                    {
                        Text = formatPrice,
                        FontSize = 14,
                        Padding = new System.Windows.Thickness(4),
                        SelectionStart = 0,
                        SelectionLength = formatPrice.Length
                    };

                    var btnPanel = new System.Windows.Controls.StackPanel
                    {
                        Orientation = System.Windows.Controls.Orientation.Horizontal,
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                        Margin = new System.Windows.Thickness(0, 10, 0, 0)
                    };

                    var okBtn = new System.Windows.Controls.Button
                    {
                        Content = "OK",
                        Width = 70,
                        Height = 28,
                        IsDefault = true,
                        Margin = new System.Windows.Thickness(0, 0, 8, 0)
                    };

                    var cancelBtn = new System.Windows.Controls.Button
                    {
                        Content = "Cancel",
                        Width = 70,
                        Height = 28,
                        IsCancel = true
                    };

                    okBtn.Click += (s, args) =>
                    {
                        double newPrice;
                        if (double.TryParse(textBox.Text, out newPrice))
                        {
                            newPrice = Instrument.MasterInstrument.RoundToTickSize(newPrice);
                            if (newPrice > 0)
                            {
                                UpdateAlertPrice(currentPrice, newPrice);
                                window.DialogResult = true;
                            }
                        }
                        else
                        {
                            System.Windows.MessageBox.Show("Invalid price value.", "Error",
                                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                        }
                    };

                    cancelBtn.Click += (s, args) => { window.DialogResult = false; };

                    btnPanel.Children.Add(okBtn);
                    btnPanel.Children.Add(cancelBtn);
                    stack.Children.Add(label);
                    stack.Children.Add(textBox);
                    stack.Children.Add(btnPanel);
                    window.Content = stack;

                    window.Loaded += (s, args) =>
                    {
                        textBox.Focus();
                        textBox.SelectAll();
                    };

                    window.ShowDialog();
                });
            }
            catch (Exception ex)
            {
                Print("RedTailQuickAlert EditAlertPrice error: " + ex.Message);
            }
        }

        private void UpdateAlertPrice(double oldPrice, double newPrice)
        {
            foreach (var alert in alertLevels)
            {
                if (Math.Abs(alert.Price - oldPrice) < TickSize * 0.5)
                {
                    // Remove old line

                    // Update price
                    alert.Price = newPrice;
                    alert.IsAbove = Close.Count > 0 && Close[0] < newPrice;

                    // Draw new line

                    SetStatus("Alert EDITED: " + oldPrice.ToString("F2") + " → " + newPrice.ToString("F2"));
                    break;
                }
            }
            ForceRefresh();
        }

        private void SetStatus(string text)
        {
            statusText = text;
            statusExpiry = DateTime.Now.AddSeconds(3);
            Print("RedTailQuickAlert: " + text);
        }

        #endregion

        #region Drawing

        // Lines are rendered directly in OnRender using chartScale for pixel-perfect accuracy

        #endregion

        protected override void OnBarUpdate()
        {
            if (CurrentBar < 1) return;

            for (int i = alertLevels.Count - 1; i >= 0; i--)
            {
                var alert = alertLevels[i];
                if (alert.Triggered && !alert.IsPersistent) continue;

                bool shouldTrigger = false;

                switch (alert.AlertType)
                {
                    case "Cross":
                        if ((Close[1] < alert.Price && Close[0] >= alert.Price) ||
                            (Close[1] > alert.Price && Close[0] <= alert.Price) ||
                            (Low[0] <= alert.Price && High[0] >= alert.Price))
                        {
                            shouldTrigger = true;
                        }
                        break;

                    case "TouchFromAbove":
                        if (Close[1] > alert.Price && Low[0] <= alert.Price)
                            shouldTrigger = true;
                        break;

                    case "TouchFromBelow":
                        if (Close[1] < alert.Price && High[0] >= alert.Price)
                            shouldTrigger = true;
                        break;
                }

                if (shouldTrigger)
                {
                    string direction = Close[0] >= alert.Price ? "↑" : "↓";
                    string message = Instrument.FullName + " " + direction + " Alert @ " +
                                     alert.Price.ToString("F2") + " | Last: " + Close[0].ToString("F2");

                    Alert(alert.Tag, Priority.High, message,
                        NinjaTrader.Core.Globals.InstallDir + @"\sounds\" + AlertSoundFile,
                        10, Brushes.Black, AlertLineColor);

                    if (alert.IsPersistent)
                    {
                        alert.IsAbove = Close[0] > alert.Price;
                    }
                    else
                    {
                        // Remove the alert entirely
                        alertLevels.RemoveAt(i);
                    }

                    SetStatus("TRIGGERED @ " + alert.Price.ToString("F2") + " " + direction);
                }
            }
        }

        protected override void OnRender(ChartControl chartControl, ChartScale chartScale)
        {
            base.OnRender(chartControl, chartScale);

            if (chartControl == null) return;

            SharpDX.Direct2D1.RenderTarget rt = RenderTarget;
            if (rt == null || ChartPanel == null) return;

            // We do NOT use the chartScale parameter for price<->pixel conversion.
            // It may reference the indicator's own scale rather than the instrument's.
            // Instead we compute directly from ChartPanel's visible price range.
            double panelMax = ChartPanel.MaxValue;
            double panelMin = ChartPanel.MinValue;
            double panelH   = ChartPanel.H;
            double panelRange = panelMax - panelMin;

            // Bail if range is invalid
            if (panelRange <= 0 || panelH <= 0) return;

            // Cache conversion info for mouse/key handlers
            cachedPanelMax   = panelMax;
            cachedPanelMin   = panelMin;
            cachedPanelH     = panelH;
            cachedPanelRange = panelRange;
            hasCachedPanel   = true;

            // Reset button rects
            removeBtnRect = new SharpDX.RectangleF(0, 0, 0, 0);
            editBtnRect   = new SharpDX.RectangleF(0, 0, 0, 0);

            // --- Convert mouse Y to price using panel values ---
            if (mouseY > 0)
            {
                mousePrice = Instrument.MasterInstrument.RoundToTickSize(
                    PixelYToPrice(mouseY, panelMax, panelMin, panelH));
            }

            // Debug output (throttled to once per second)
            if (DebugMode && DateTime.Now > lastDebugTime.AddSeconds(1) && alertLevels.Count > 0)
            {
                lastDebugTime = DateTime.Now;
                Print("--- DEBUG OnRender ---");
                Print("  mouseY pixel: " + mouseY.ToString("F1"));
                Print("  mousePrice (from chartScale): " + mousePrice);
                Print("  panelMax: " + panelMax);
                Print("  panelMin: " + panelMin);
                Print("  ChartPanel.H: " + ChartPanel.H);
                Print("  ChartPanel.W: " + ChartPanel.W);
                Print("  chartControl.CanvasRight: " + chartControl.CanvasRight);
                foreach (var alert in alertLevels)
                {
                    float alertPixelY = PriceToPixelY(alert.Price, panelMax, panelMin, panelH);
                    double reversePrice = PixelYToPrice(alertPixelY, panelMax, panelMin, panelH);
                    Print("  Alert [" + alert.Tag + "]: price=" + alert.Price +
                          " -> pixelY=" + alertPixelY.ToString("F1") +
                          " -> reversePrice=" + reversePrice.ToString("F4") +
                          " | pixelDist from mouse=" + Math.Abs(mouseY - alertPixelY).ToString("F1") + "px");
                }
                Print("  mouseNearAlert: " + mouseNearAlert + " | nearestAlertPrice: " + nearestAlertPrice);
                Print("----------------------");
            }

            // --- Proximity checks for alert buttons (use previous frame rects) ---
            mouseNearAlert = false;
            nearestAlertPrice = 0;
            double minDist = double.MaxValue;

            foreach (var alert in alertLevels)
            {
                if (alert.Triggered && !alert.IsPersistent) continue;

                // Use pixel distance for accurate proximity
                float alertY = PriceToPixelY(alert.Price, panelMax, panelMin, panelH);
                double pixelDist = Math.Abs(mouseY - alertY);

                if (pixelDist < 20 && pixelDist < minDist)
                {
                    minDist = pixelDist;
                    nearestAlertPrice = alert.Price;
                    mouseNearAlert = true;
                }
            }

            // Keep active if mouse is inside the previous frame's button areas
            if (!mouseNearAlert && 
                ((prevRemoveBtnRect.Width > 0 &&
                  mouseX >= prevRemoveBtnRect.Left - 4 && mouseX <= prevRemoveBtnRect.Right + 4 &&
                  mouseY >= prevRemoveBtnRect.Top - 4 && mouseY <= prevRemoveBtnRect.Bottom + 4) ||
                 (prevEditBtnRect.Width > 0 &&
                  mouseX >= prevEditBtnRect.Left - 4 && mouseX <= prevEditBtnRect.Right + 4 &&
                  mouseY >= prevEditBtnRect.Top - 4 && mouseY <= prevEditBtnRect.Bottom + 4)))
            {
                mouseNearAlert = true;
                nearestAlertPrice = lastNearestAlertPrice;
            }

            if (nearestAlertPrice > 0)
                lastNearestAlertPrice = nearestAlertPrice;

            // Button hover detection against previous frame rects
            mouseOverRemoveBtn = mouseNearAlert &&
                prevRemoveBtnRect.Width > 0 &&
                mouseX >= prevRemoveBtnRect.Left && mouseX <= prevRemoveBtnRect.Right &&
                mouseY >= prevRemoveBtnRect.Top && mouseY <= prevRemoveBtnRect.Bottom;

            mouseOverEditBtn = mouseNearAlert &&
                prevEditBtnRect.Width > 0 &&
                mouseX >= prevEditBtnRect.Left && mouseX <= prevEditBtnRect.Right &&
                mouseY >= prevEditBtnRect.Top && mouseY <= prevEditBtnRect.Bottom;

            // Now reset current frame rects (will be populated during rendering)
            removeBtnRect = new SharpDX.RectangleF(0, 0, 0, 0);
            editBtnRect   = new SharpDX.RectangleF(0, 0, 0, 0);

            // --- Crosshair preview line at mouse price ---
            if (ShowCrosshairPreview && mousePrice > 0)
            {
                float y = PriceToPixelY(mousePrice, panelMax, panelMin, panelH);
                var previewBrush = CrosshairHighlightColor.ToDxBrush(rt);

                using (var strokeStyle = new SharpDX.Direct2D1.StrokeStyle(rt.Factory,
                    new SharpDX.Direct2D1.StrokeStyleProperties
                    {
                        DashStyle = SharpDX.Direct2D1.DashStyle.Dot
                    }))
                {
                    rt.DrawLine(
                        new SharpDX.Vector2(0, y),
                        new SharpDX.Vector2(chartControl.CanvasRight, y),
                        previewBrush, 1f, strokeStyle);
                }

                previewBrush.Dispose();
            }

            // --- Render all active alert lines ---
            {
                var alertLineBrush = AlertLineColor.ToDxBrush(rt);

                // Determine SharpDX dash style from NT DashStyleHelper
                SharpDX.Direct2D1.DashStyle dxDash;
                switch (AlertLineStyle)
                {
                    case DashStyleHelper.Dash:       dxDash = SharpDX.Direct2D1.DashStyle.Dash; break;
                    case DashStyleHelper.DashDot:    dxDash = SharpDX.Direct2D1.DashStyle.DashDot; break;
                    case DashStyleHelper.DashDotDot: dxDash = SharpDX.Direct2D1.DashStyle.DashDotDot; break;
                    case DashStyleHelper.Dot:        dxDash = SharpDX.Direct2D1.DashStyle.Dot; break;
                    default:                         dxDash = SharpDX.Direct2D1.DashStyle.Solid; break;
                }

                SharpDX.Direct2D1.StrokeStyle lineStroke = null;
                if (dxDash != SharpDX.Direct2D1.DashStyle.Solid)
                {
                    lineStroke = new SharpDX.Direct2D1.StrokeStyle(rt.Factory,
                        new SharpDX.Direct2D1.StrokeStyleProperties { DashStyle = dxDash });
                }

                foreach (var alert in alertLevels)
                {
                    if (alert.Triggered && !alert.IsPersistent) continue;

                    float ay = PriceToPixelY(alert.Price, panelMax, panelMin, panelH);

                    if (DebugMode && DateTime.Now > lastDebugTime.AddMilliseconds(500))
                    {
                        Print("  DRAWING LINE [" + alert.Tag + "]: price=" + alert.Price +
                              " at pixelY=" + ay.ToString("F1") +
                              " canvasRight=" + chartControl.CanvasRight);
                    }

                    if (lineStroke != null)
                        rt.DrawLine(new SharpDX.Vector2(0, ay), new SharpDX.Vector2(chartControl.CanvasRight, ay),
                            alertLineBrush, AlertLineWidth, lineStroke);
                    else
                        rt.DrawLine(new SharpDX.Vector2(0, ay), new SharpDX.Vector2(chartControl.CanvasRight, ay),
                            alertLineBrush, AlertLineWidth);
                }

                if (lineStroke != null) lineStroke.Dispose();
                alertLineBrush.Dispose();
            }

            // --- Edit/Remove buttons when mouse is near an alert ---
            if (mouseNearAlert && nearestAlertPrice > 0)
            {
                float y = PriceToPixelY(nearestAlertPrice, panelMax, panelMin, panelH);

                // Highlight the alert line
                var highlightBrush = new SharpDX.Direct2D1.SolidColorBrush(rt,
                    new SharpDX.Color4(1f, 0.3f, 0.3f, 0.5f));

                rt.DrawLine(
                    new SharpDX.Vector2(0, y),
                    new SharpDX.Vector2(chartControl.CanvasRight, y),
                    highlightBrush, 3f);

                // Draw Edit and Remove buttons side by side
                float btnW = 74f;
                float btnH = 26f;
                float btnGap = 6f;
                float totalW = btnW * 2 + btnGap;
                float btnStartX = chartControl.CanvasRight - totalW - 12;
                float btnY = y - btnH - 5;

                // --- Edit button (left) ---
                float editX = btnStartX;
                editBtnRect = new SharpDX.RectangleF(editX, btnY, btnW, btnH);

                SharpDX.Color4 editBgColor = mouseOverEditBtn
                    ? new SharpDX.Color4(0.2f, 0.5f, 0.85f, 0.95f)
                    : new SharpDX.Color4(0.12f, 0.35f, 0.65f, 0.9f);
                SharpDX.Color4 editBorderColor = new SharpDX.Color4(0.4f, 0.65f, 1f, 1f);

                var editBgBrush = new SharpDX.Direct2D1.SolidColorBrush(rt, editBgColor);
                var editBorderBrush = new SharpDX.Direct2D1.SolidColorBrush(rt, editBorderColor);
                var editTextBrush = new SharpDX.Direct2D1.SolidColorBrush(rt, new SharpDX.Color4(1f, 1f, 1f, 1f));

                var editRoundedRect = new SharpDX.Direct2D1.RoundedRectangle
                {
                    Rect = editBtnRect,
                    RadiusX = 4f,
                    RadiusY = 4f
                };

                rt.FillRoundedRectangle(editRoundedRect, editBgBrush);
                rt.DrawRoundedRectangle(editRoundedRect, editBorderBrush, 1f);

                var editFormat = new SharpDX.DirectWrite.TextFormat(
                    Core.Globals.DirectWriteFactory, "Arial", SharpDX.DirectWrite.FontWeight.Bold,
                    SharpDX.DirectWrite.FontStyle.Normal, 12f);
                editFormat.TextAlignment = SharpDX.DirectWrite.TextAlignment.Center;
                editFormat.ParagraphAlignment = SharpDX.DirectWrite.ParagraphAlignment.Center;

                var editLayout = new SharpDX.DirectWrite.TextLayout(
                    Core.Globals.DirectWriteFactory, "✎ Edit", editFormat, btnW, btnH);

                rt.DrawTextLayout(new SharpDX.Vector2(editX, btnY), editLayout, editTextBrush);

                editLayout.Dispose();
                editFormat.Dispose();
                editBgBrush.Dispose();
                editBorderBrush.Dispose();
                editTextBrush.Dispose();

                // --- Remove button (right) ---
                float removeX = editX + btnW + btnGap;
                removeBtnRect = new SharpDX.RectangleF(removeX, btnY, btnW, btnH);

                SharpDX.Color4 btnBgColor = mouseOverRemoveBtn
                    ? new SharpDX.Color4(0.85f, 0.15f, 0.15f, 0.95f)
                    : new SharpDX.Color4(0.65f, 0.1f, 0.1f, 0.9f);
                SharpDX.Color4 btnBorderColor = new SharpDX.Color4(1f, 0.4f, 0.4f, 1f);
                SharpDX.Color4 btnTextColor = new SharpDX.Color4(1f, 1f, 1f, 1f);

                var btnBgBrush = new SharpDX.Direct2D1.SolidColorBrush(rt, btnBgColor);
                var btnBorderBrush = new SharpDX.Direct2D1.SolidColorBrush(rt, btnBorderColor);
                var btnTextBrush = new SharpDX.Direct2D1.SolidColorBrush(rt, btnTextColor);

                var roundedRect = new SharpDX.Direct2D1.RoundedRectangle
                {
                    Rect = removeBtnRect,
                    RadiusX = 4f,
                    RadiusY = 4f
                };

                rt.FillRoundedRectangle(roundedRect, btnBgBrush);
                rt.DrawRoundedRectangle(roundedRect, btnBorderBrush, 1f);

                // Button text
                var btnFormat = new SharpDX.DirectWrite.TextFormat(
                    Core.Globals.DirectWriteFactory, "Arial", SharpDX.DirectWrite.FontWeight.Bold,
                    SharpDX.DirectWrite.FontStyle.Normal, 12f);
                btnFormat.TextAlignment = SharpDX.DirectWrite.TextAlignment.Center;
                btnFormat.ParagraphAlignment = SharpDX.DirectWrite.ParagraphAlignment.Center;

                var btnLayout = new SharpDX.DirectWrite.TextLayout(
                    Core.Globals.DirectWriteFactory, "✕ Remove", btnFormat, btnW, btnH);

                rt.DrawTextLayout(new SharpDX.Vector2(removeX, btnY), btnLayout, btnTextBrush);

                btnLayout.Dispose();
                btnFormat.Dispose();
                btnBgBrush.Dispose();
                btnBorderBrush.Dispose();
                btnTextBrush.Dispose();
                highlightBrush.Dispose();
            }

            // --- Status toast ---
            if (!string.IsNullOrEmpty(statusText) && DateTime.Now < statusExpiry)
            {
                var statusFormat = new SharpDX.DirectWrite.TextFormat(
                    Core.Globals.DirectWriteFactory, "Arial", SharpDX.DirectWrite.FontWeight.Bold,
                    SharpDX.DirectWrite.FontStyle.Normal, 13f);
                var statusLayout = new SharpDX.DirectWrite.TextLayout(
                    Core.Globals.DirectWriteFactory, statusText, statusFormat, 400, 30);

                var bgBrush = new SharpDX.Direct2D1.SolidColorBrush(rt,
                    new SharpDX.Color4(0f, 0f, 0f, 0.85f));

                var roundedBg = new SharpDX.Direct2D1.RoundedRectangle
                {
                    Rect = new SharpDX.RectangleF(10, 10, statusLayout.Metrics.Width + 24, 30),
                    RadiusX = 4f,
                    RadiusY = 4f
                };
                rt.FillRoundedRectangle(roundedBg, bgBrush);

                bool isTriggered = statusText.Contains("TRIGGERED");
                bool isRemoved = statusText.Contains("REMOVED") || statusText.Contains("CLEARED");
                SharpDX.Color4 textColor = isTriggered
                    ? new SharpDX.Color4(1f, 0.9f, 0f, 1f)
                    : isRemoved
                        ? new SharpDX.Color4(1f, 0.4f, 0.4f, 1f)
                        : new SharpDX.Color4(0f, 1f, 0.6f, 1f);

                var textBrush = new SharpDX.Direct2D1.SolidColorBrush(rt, textColor);
                rt.DrawTextLayout(new SharpDX.Vector2(22, 14), statusLayout, textBrush);

                statusLayout.Dispose();
                statusFormat.Dispose();
                bgBrush.Dispose();
                textBrush.Dispose();
            }

            // --- Active alert count badge ---
            int activeCount = alertLevels.Count(a => !a.Triggered || a.IsPersistent);
            if (activeCount > 0)
            {
                string countText = "⚠ " + activeCount + " Alert" + (activeCount > 1 ? "s" : "");
                var countFormat = new SharpDX.DirectWrite.TextFormat(
                    Core.Globals.DirectWriteFactory, "Arial", SharpDX.DirectWrite.FontWeight.SemiBold,
                    SharpDX.DirectWrite.FontStyle.Normal, 11f);
                var countLayout = new SharpDX.DirectWrite.TextLayout(
                    Core.Globals.DirectWriteFactory, countText, countFormat, 120, 22);

                float badgeW = countLayout.Metrics.Width + 16;
                float badgeX = chartControl.CanvasRight - badgeW - 10;

                var countBg = new SharpDX.Direct2D1.SolidColorBrush(rt,
                    new SharpDX.Color4(0.15f, 0.15f, 0.15f, 0.85f));
                var countBorder = new SharpDX.Direct2D1.SolidColorBrush(rt,
                    new SharpDX.Color4(1f, 0.85f, 0f, 0.6f));
                var countFg = new SharpDX.Direct2D1.SolidColorBrush(rt,
                    new SharpDX.Color4(1f, 0.9f, 0.3f, 1f));

                var badgeRect = new SharpDX.Direct2D1.RoundedRectangle
                {
                    Rect = new SharpDX.RectangleF(badgeX, 10, badgeW, 22),
                    RadiusX = 4f,
                    RadiusY = 4f
                };

                rt.FillRoundedRectangle(badgeRect, countBg);
                rt.DrawRoundedRectangle(badgeRect, countBorder, 1f);
                rt.DrawTextLayout(new SharpDX.Vector2(badgeX + 8, 11), countLayout, countFg);

                countLayout.Dispose();
                countFormat.Dispose();
                countBg.Dispose();
                countBorder.Dispose();
                countFg.Dispose();
            }

            // --- Price axis labels for active alerts ---
            if (ShowPriceLabel)
            {
                foreach (var alert in alertLevels)
                {
                    if (alert.Triggered && !alert.IsPersistent) continue;

                    float y = PriceToPixelY(alert.Price, panelMax, panelMin, panelH);
                    string priceStr = Instrument.MasterInstrument.FormatPrice(alert.Price);

                    // Tag dimensions
                    float tagH = 18f;
                    float tagPad = 6f;

                    var tagFormat = new SharpDX.DirectWrite.TextFormat(
                        Core.Globals.DirectWriteFactory, "Arial", SharpDX.DirectWrite.FontWeight.Bold,
                        SharpDX.DirectWrite.FontStyle.Normal, 11f);
                    var tagLayout = new SharpDX.DirectWrite.TextLayout(
                        Core.Globals.DirectWriteFactory, priceStr, tagFormat, 120, tagH);

                    float tagW = tagLayout.Metrics.Width + tagPad * 2;
                    float tagX = chartControl.CanvasRight + 1;
                    float tagY = y - tagH / 2;

                    // Background matches alert line color
                    var alertColorBrush = AlertLineColor.ToDxBrush(rt);
                    var tagTextBrush = new SharpDX.Direct2D1.SolidColorBrush(rt,
                        new SharpDX.Color4(0f, 0f, 0f, 1f));

                    // Draw tag background
                    rt.FillRectangle(new SharpDX.RectangleF(tagX, tagY, tagW, tagH), alertColorBrush);

                    // Draw small arrow pointing left into the chart
                    var arrowGeo = new SharpDX.Direct2D1.PathGeometry(rt.Factory);
                    var sink = arrowGeo.Open();
                    sink.BeginFigure(new SharpDX.Vector2(tagX, tagY), SharpDX.Direct2D1.FigureBegin.Filled);
                    sink.AddLine(new SharpDX.Vector2(tagX - 6, y));
                    sink.AddLine(new SharpDX.Vector2(tagX, tagY + tagH));
                    sink.EndFigure(SharpDX.Direct2D1.FigureEnd.Closed);
                    sink.Close();
                    rt.FillGeometry(arrowGeo, alertColorBrush);
                    arrowGeo.Dispose();

                    // Draw price text
                    rt.DrawTextLayout(new SharpDX.Vector2(tagX + tagPad, tagY + 1), tagLayout, tagTextBrush);

                    tagLayout.Dispose();
                    tagFormat.Dispose();
                    alertColorBrush.Dispose();
                    tagTextBrush.Dispose();
                }
            }

            // Save button rects for next frame's hover/proximity detection
            prevRemoveBtnRect = removeBtnRect;
            prevEditBtnRect   = editBtnRect;

            // --- Debug overlay on chart ---
            if (DebugMode)
            {
                var debugLines = new List<string>();
                debugLines.Add("=== RedTail Quick Alert DEBUG ===");
                debugLines.Add("mouseY: " + mouseY.ToString("F1") + "px | mousePrice: " + mousePrice);
                debugLines.Add("Panel range: " + panelMin.ToString("F2") + " - " + panelMax.ToString("F2"));
                debugLines.Add("Close[0] pixelY check: " + (Close.Count > 0 ? PriceToPixelY(Close[0], panelMax, panelMin, panelH).ToString("F1") : "N/A"));
                debugLines.Add("ChartPanel.H: " + panelH + " | CanvasRight: " + chartControl.CanvasRight);
                debugLines.Add("TickSize: " + TickSize + " | Instrument: " + Instrument.FullName);
                debugLines.Add("mouseNearAlert: " + mouseNearAlert + " | nearestAlertPrice: " + nearestAlertPrice);
                debugLines.Add("Alerts: " + alertLevels.Count);
                foreach (var alert in alertLevels)
                {
                    float apy = PriceToPixelY(alert.Price, panelMax, panelMin, panelH);
                    debugLines.Add("  [" + alert.Tag + "] price=" + alert.Price +
                        " pixelY=" + apy.ToString("F1") +
                        " distFromMouse=" + Math.Abs(mouseY - apy).ToString("F1") + "px" +
                        (alert.Triggered ? " TRIGGERED" : ""));
                }

                var dbgFormat = new SharpDX.DirectWrite.TextFormat(
                    Core.Globals.DirectWriteFactory, "Consolas", 10f);
                string dbgText = string.Join("\n", debugLines);
                var dbgLayout = new SharpDX.DirectWrite.TextLayout(
                    Core.Globals.DirectWriteFactory, dbgText, dbgFormat, 500, 400);

                float dbgX = 10;
                float dbgY = 50;
                float dbgW = dbgLayout.Metrics.Width + 16;
                float dbgH = dbgLayout.Metrics.Height + 12;

                var dbgBg = new SharpDX.Direct2D1.SolidColorBrush(rt,
                    new SharpDX.Color4(0f, 0f, 0f, 0.85f));
                var dbgFg = new SharpDX.Direct2D1.SolidColorBrush(rt,
                    new SharpDX.Color4(0f, 1f, 0f, 1f));
                var dbgBorder = new SharpDX.Direct2D1.SolidColorBrush(rt,
                    new SharpDX.Color4(0f, 0.6f, 0f, 0.8f));

                rt.FillRectangle(new SharpDX.RectangleF(dbgX, dbgY, dbgW, dbgH), dbgBg);
                rt.DrawRectangle(new SharpDX.RectangleF(dbgX, dbgY, dbgW, dbgH), dbgBorder, 1f);
                rt.DrawTextLayout(new SharpDX.Vector2(dbgX + 8, dbgY + 6), dbgLayout, dbgFg);

                dbgLayout.Dispose();
                dbgFormat.Dispose();
                dbgBg.Dispose();
                dbgFg.Dispose();
                dbgBorder.Dispose();
            }
        }

        #region Helpers

        private bool IsModifierMatch(bool ctrlHeld, bool shiftHeld, ModifierKey required)
        {
            switch (required)
            {
                case ModifierKey.None:
                    return !ctrlHeld && !shiftHeld;
                case ModifierKey.Ctrl:
                    return ctrlHeld && !shiftHeld;
                case ModifierKey.Shift:
                    return !ctrlHeld && shiftHeld;
                case ModifierKey.CtrlShift:
                    return ctrlHeld && shiftHeld;
                default:
                    return false;
            }
        }

        // Price <-> Pixel conversion using ChartPanel's visible range
        private float PriceToPixelY(double price, double pMax, double pMin, double pH)
        {
            if (pMax - pMin <= 0) return 0;
            return (float)(pH * (pMax - price) / (pMax - pMin));
        }

        private double PixelYToPrice(double pixY, double pMax, double pMin, double pH)
        {
            if (pH <= 0) return 0;
            return pMax - (pixY / pH * (pMax - pMin));
        }

        #endregion

        #region Properties

        // --- Hotkey Settings ---

        [Display(Name = "Hotkey Modifier", Description = "Modifier key required with alert hotkey",
            Order = 1, GroupName = "1. Hotkeys")]
        public ModifierKey HotkeyModifier { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Alert Hotkey", Description = "Letter or key name to set alert (e.g. A, B, F1, Space)",
            Order = 2, GroupName = "1. Hotkeys")]
        public string AlertHotkeyLetter { get; set; }

        [Display(Name = "Remove All Modifier", Description = "Modifier for remove all hotkey",
            Order = 3, GroupName = "1. Hotkeys")]
        public ModifierKey RemoveAllModifier { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Remove All Hotkey", Description = "Key name to remove all alerts (e.g. Delete, F2, X)",
            Order = 4, GroupName = "1. Hotkeys")]
        public string RemoveAllHotkeyLetter { get; set; }

        // --- Alert Settings ---

        [Display(Name = "Trigger Type", Description = "How the alert is triggered",
            Order = 1, GroupName = "2. Alert Settings")]
        public AlertTriggerMode AlertTriggerType { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Persistent Alerts", Description = "If true, alerts keep firing on each cross instead of one-time",
            Order = 2, GroupName = "2. Alert Settings")]
        public bool PersistentAlerts { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Alert Sound File", Description = "Sound file name in NinjaTrader sounds folder",
            Order = 3, GroupName = "2. Alert Settings")]
        public string AlertSoundFile { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Show Popup", Description = "Show NinjaTrader alert popup when triggered",
            Order = 4, GroupName = "2. Alert Settings")]
        public bool ShowPopup { get; set; }

        // --- Visual Settings ---

        [XmlIgnore]
        [Display(Name = "Alert Line Color", Description = "Color of active alert lines",
            Order = 1, GroupName = "3. Visuals")]
        public Brush AlertLineColor { get; set; }

        [Browsable(false)]
        public string AlertLineColorSerializable
        {
            get { return Serialize.BrushToString(AlertLineColor); }
            set { AlertLineColor = Serialize.StringToBrush(value); }
        }

        [XmlIgnore]
        [Display(Name = "Triggered Line Color", Description = "Color of triggered alert lines",
            Order = 2, GroupName = "3. Visuals")]
        public Brush TriggeredLineColor { get; set; }

        [Browsable(false)]
        public string TriggeredLineColorSerializable
        {
            get { return Serialize.BrushToString(TriggeredLineColor); }
            set { TriggeredLineColor = Serialize.StringToBrush(value); }
        }

        [Display(Name = "Alert Line Style", Order = 3, GroupName = "3. Visuals")]
        public DashStyleHelper AlertLineStyle { get; set; }

        [Range(1, 5)]
        [Display(Name = "Alert Line Width", Order = 4, GroupName = "3. Visuals")]
        public int AlertLineWidth { get; set; }

        [Range(8, 24)]
        [Display(Name = "Label Font Size", Order = 5, GroupName = "3. Visuals")]
        public int AlertLabelFontSize { get; set; }

        [Display(Name = "Show Price Label", Description = "Show alert price tag on the Y-axis price panel",
            Order = 6, GroupName = "3. Visuals")]
        public bool ShowPriceLabel { get; set; }

        [XmlIgnore]
        [Display(Name = "Crosshair Preview Color", Description = "Color of the preview line at mouse position",
            Order = 7, GroupName = "3. Visuals")]
        public Brush CrosshairHighlightColor { get; set; }

        [Browsable(false)]
        public string CrosshairHighlightColorSerializable
        {
            get { return Serialize.BrushToString(CrosshairHighlightColor); }
            set { CrosshairHighlightColor = Serialize.StringToBrush(value); }
        }

        [Display(Name = "Show Crosshair Preview", Description = "Show dotted line at mouse position",
            Order = 8, GroupName = "3. Visuals")]
        public bool ShowCrosshairPreview { get; set; }

        [Display(Name = "Debug Mode", Description = "Print debug info to NinjaTrader Output window",
            Order = 1, GroupName = "4. Debug")]
        public bool DebugMode { get; set; }

        #endregion
    }

    public enum AlertTriggerMode
    {
        Cross,
        TouchFromAbove,
        TouchFromBelow
    }

    public enum ModifierKey
    {
        None,
        Ctrl,
        Shift,
        CtrlShift
    }
}

#region NinjaScript generated code. Neither change nor remove.

namespace NinjaTrader.NinjaScript.Indicators
{
	public partial class Indicator : NinjaTrader.Gui.NinjaScript.IndicatorRenderBase
	{
		private RedTailQuickAlert[] cacheRedTailQuickAlert;
		public RedTailQuickAlert RedTailQuickAlert(string alertHotkeyLetter, string removeAllHotkeyLetter, bool persistentAlerts, string alertSoundFile, bool showPopup)
		{
			return RedTailQuickAlert(Input, alertHotkeyLetter, removeAllHotkeyLetter, persistentAlerts, alertSoundFile, showPopup);
		}

		public RedTailQuickAlert RedTailQuickAlert(ISeries<double> input, string alertHotkeyLetter, string removeAllHotkeyLetter, bool persistentAlerts, string alertSoundFile, bool showPopup)
		{
			if (cacheRedTailQuickAlert != null)
				for (int idx = 0; idx < cacheRedTailQuickAlert.Length; idx++)
					if (cacheRedTailQuickAlert[idx] != null && cacheRedTailQuickAlert[idx].AlertHotkeyLetter == alertHotkeyLetter && cacheRedTailQuickAlert[idx].RemoveAllHotkeyLetter == removeAllHotkeyLetter && cacheRedTailQuickAlert[idx].PersistentAlerts == persistentAlerts && cacheRedTailQuickAlert[idx].AlertSoundFile == alertSoundFile && cacheRedTailQuickAlert[idx].ShowPopup == showPopup && cacheRedTailQuickAlert[idx].EqualsInput(input))
						return cacheRedTailQuickAlert[idx];
			return CacheIndicator<RedTailQuickAlert>(new RedTailQuickAlert(){ AlertHotkeyLetter = alertHotkeyLetter, RemoveAllHotkeyLetter = removeAllHotkeyLetter, PersistentAlerts = persistentAlerts, AlertSoundFile = alertSoundFile, ShowPopup = showPopup }, input, ref cacheRedTailQuickAlert);
		}
	}
}

namespace NinjaTrader.NinjaScript.MarketAnalyzerColumns
{
	public partial class MarketAnalyzerColumn : MarketAnalyzerColumnBase
	{
		public Indicators.RedTailQuickAlert RedTailQuickAlert(string alertHotkeyLetter, string removeAllHotkeyLetter, bool persistentAlerts, string alertSoundFile, bool showPopup)
		{
			return indicator.RedTailQuickAlert(Input, alertHotkeyLetter, removeAllHotkeyLetter, persistentAlerts, alertSoundFile, showPopup);
		}

		public Indicators.RedTailQuickAlert RedTailQuickAlert(ISeries<double> input , string alertHotkeyLetter, string removeAllHotkeyLetter, bool persistentAlerts, string alertSoundFile, bool showPopup)
		{
			return indicator.RedTailQuickAlert(input, alertHotkeyLetter, removeAllHotkeyLetter, persistentAlerts, alertSoundFile, showPopup);
		}
	}
}

namespace NinjaTrader.NinjaScript.Strategies
{
	public partial class Strategy : NinjaTrader.Gui.NinjaScript.StrategyRenderBase
	{
		public Indicators.RedTailQuickAlert RedTailQuickAlert(string alertHotkeyLetter, string removeAllHotkeyLetter, bool persistentAlerts, string alertSoundFile, bool showPopup)
		{
			return indicator.RedTailQuickAlert(Input, alertHotkeyLetter, removeAllHotkeyLetter, persistentAlerts, alertSoundFile, showPopup);
		}

		public Indicators.RedTailQuickAlert RedTailQuickAlert(ISeries<double> input , string alertHotkeyLetter, string removeAllHotkeyLetter, bool persistentAlerts, string alertSoundFile, bool showPopup)
		{
			return indicator.RedTailQuickAlert(input, alertHotkeyLetter, removeAllHotkeyLetter, persistentAlerts, alertSoundFile, showPopup);
		}
	}
}

#endregion
