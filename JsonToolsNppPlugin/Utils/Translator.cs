using JSON_Tools.JSON_Tools;
using Kbg.NppPluginNET.PluginInfrastructure;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace JSON_Tools.Utils
{
    public static class Translator
    {
        private static JObject translations = null;
        public static bool HasTranslations => !(translations is null);

        public static bool HasLoadedAtStartup { get; private set; } = false;

        public static string languageName { get; private set; } = DEFAULT_LANG;

        public const string DEFAULT_LANG = "english";
        /// <summary>
        /// whether to use the Windows culture (see below) to determine translation language in some cases<br></br>
        /// This is currently false because of issue 82 (https://github.com/molsonkiko/JsonToolsNppPlugin/issues/82)
        /// </summary>
        public const bool CHECK_WINDOWS_CULTURE = false;
        public static readonly string translationDir = Path.Combine(Npp.pluginDllDirectory, "translation");

        public static void LoadTranslations(bool atStartup = true, string preferredLang = null)
        {
            if (atStartup && HasLoadedAtStartup)
                return;
            HasLoadedAtStartup = true;
            if (preferredLang == null)
            {
                // first try to use the Notepad++ nativeLang.xml config file to determine the user's language preference
                string nativeLangXmlFname = Path.Combine(Npp.notepad.GetConfigDirectory(), "..", "..", "nativeLang.xml");
                if (File.Exists(nativeLangXmlFname))
                {
                    try
                    {
                        string nativeLangXml;
                        using (var reader = new StreamReader(File.OpenRead(nativeLangXmlFname), Encoding.UTF8, true))
                        {
                            nativeLangXml = reader.ReadToEnd();
                        }
                        Match match = Regex.Match(nativeLangXml, "<Native-Langue .*? filename=\"(.*?)\\.xml\"");
                        if (match.Success)
                            languageName = match.Groups[1].Value.Trim().ToLower();
                    }
                    catch //(Exception ex)
                    {
                        //MessageBox.Show($"While attempting to determine native language preference from Notepad++ config XML, got an error:\r\n{ex}");
                    }
                }
#if CHECK_WINDOWS_CULTURE
                // as a fallback, try to determine the user's language by asking Windows for their current culture
                if (languageName == DEFAULT_LANG || !TryGetTranslationFileName(languageName, out _))
                {
                    CultureInfo currentCulture = CultureInfo.CurrentCulture;
                    string languageFullname = currentCulture.EnglishName;
                    languageName = languageFullname.Split(' ')[0].ToLower();
                    if (languageName == "Unknown")
                        languageName = currentCulture.Parent.EnglishName.Split(' ')[0].ToLower();
                }
#endif
            }
            else
            {
                languageName = preferredLang;
            }
            if (languageName == DEFAULT_LANG)
            {
                //MessageBox.Show("Not loading translations, because english is the current culture language");
                return;
            }
            if (!TryGetTranslationFileName(languageName, out string translationFilename))
            {
                //MessageBox.Show($"Could not find a translation file for language {languageFirstname} in directory {translationDir}");
                languageName = DEFAULT_LANG;
                return;
            }
            FileInfo translationFile = new FileInfo(translationFilename);
            try
            {
                var parser = new JsonParser(LoggerLevel.JSON5);
                string translationFileText;
                using (var fp = new StreamReader(translationFile.OpenRead(), Encoding.UTF8, true))
                {
                    translationFileText = fp.ReadToEnd();
                }
                translations = (JObject)parser.Parse(translationFileText);
                //MessageBox.Show($"Found and successfully parsed translation file at path {translationFilename}");
            }
            catch/* (exception ex)*/
            {
                languageName = DEFAULT_LANG;
                //MessageBox.Show($"While attempting to parse translation file {translationFilename}, got an exception:\r\n{RemesParser.PrettifyException(ex)}");
            }
        }

        private static bool TryGetTranslationFileName(string langName, out string translationFilename)
        {
            translationFilename = Path.Combine(translationDir, langName + ".json5");
            if (!File.Exists(translationFilename))
            {
                translationFilename = null;
                return false;
            }
            return true;
        }

        /// <summary>
        /// Find the string at the end of a sequence of keys in translations, returning false if no such string was found.<br></br>
        /// For example:<br></br>
        /// <example>
        /// Suppose translations is
        /// <code>{"foo": {"bar": "1", "rnq": "2"}, "quz": "3"}</code>
        /// - TryGetTranslationAtPath(["foo", "bar"], out JNode result) would set result to "1" and return <i>true</i><br></br>
        /// - TryGetTranslationAtPath(["foo", "rnq"], out JNode result) would set result to "2" and return <i>true</i><br></br>
        /// - TryGetTranslationAtPath(["blah", "rnq"], out JNode result) would set result to null and return <i>false</i><br></br>
        /// - TryGetTranslationAtPath(["foo", "rnq", "b"], out JNode result) would set result to null and return <i>false</i><br></br>
        /// - TryGetTranslationAtPath(["foo", "b"], out JNode result) would set result to null and return <i>false</i><br></br>
        /// - TryGetTranslationAtPath(["quz"], out JNode result) would set result to "3" and return <i>true</i><br></br>
        /// - TryGetTranslationAtPath(["foo"], out JNode result) would set result to {"bar": "1", "rnq": "2"} and return <i>true</i><br></br>
        /// </example>
        /// </summary>
        /// <param name="pathToTrans"></param>
        /// <param name="result"></param>
        /// <returns></returns>
        public static bool TryGetTranslationAtPath(string[] pathToTrans, out JNode result)
        {
            result = null;
            if (!(translations is JObject trans) || pathToTrans.Length == 0)
                return false;
            int pathLen = pathToTrans.Length;
            JNode child = new JNode();
            for (int ii = 0; ii < pathLen; ii++)
            {
                string key = pathToTrans[ii];
                if (!trans.TryGetValue(key, out child))
                    return false;
                if (ii < pathLen - 1)
                {
                    if (child is JObject childObj)
                        trans = childObj;
                    else
                        return false;
                }
            }
            result = child;
            return true;
        }

        public static string GetTranslatedMenuItem(string menuItem)
        {
            if (translations is JObject jobj
                && jobj.TryGetValue("menuItems", out JNode menuItemsObjNode)
                && menuItemsObjNode is JObject menuItemsObj
                && menuItemsObj.TryGetValue(menuItem, out JNode menuItemNode)
                && menuItemNode.value is string s)
            {
                if (s.Length > FuncItem.MAX_FUNC_ITEM_NAME_LENGTH)
                {
                    MessageBox.Show($"The translation {JNode.StrToString(s, true)} has {s.Length} characters, " +
                        $"but it must have {FuncItem.MAX_FUNC_ITEM_NAME_LENGTH} or fewer characters.\r\n" +
                        $"Because of this, the untranslated command, {JNode.StrToString(menuItem, true)} is being used.",
                        "Too many characters in menu item translation",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    return menuItem;
                }
                return s;
            }
            return menuItem;
        }

        /// <summary>
        /// Finds the appropriate translation for a <see cref="MessageBox"/> (using <paramref name="caption"/> as key in the "messageBoxes" field), then displays it and returns the result of <see cref="MessageBox.Show(string, string, MessageBoxButtons, MessageBoxIcon)"/>
        /// </summary>
        /// <param name="text">the text of the MessageBox, which may be a format string of the form "expected {0}, got {1}"</param>
        /// <param name="caption">the text of the MessageBox, which may be a format string of the form "expected {0}, got {1}"</param>
        /// <param name="buttons">which buttons to show in the MB</param>
        /// <param name="icon">the icon to use</param>
        /// <param name="nTextParams">the first nTextParams values in the <paramref name="formattingParams"/> are used to format the <paramref name="text"/> argument</param>
        /// <param name="nCaptionParams">the first nTextParams values in the <paramref name="formattingParams"/> are used to format the <paramref name="text"/> argument</param>
        /// <param name="formattingParams">all values in this array after the first <paramref name="nTextParams"/> are used to format the caption</param>
        /// <returns>the result of MessageBox.Show with the translated box</returns>
        public static DialogResult ShowTranslatedMessageBox(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, int nTextParams = 0, params object[] formattingParams)
        {
            string translatedText = text, translatedCaption = caption;
            if (translations is JObject jobj
                && jobj.TryGetValue("messageBoxes", out JNode messagesNode) && messagesNode is JObject messages
                && messages.TryGetValue(caption, out JNode mbTransNode) && mbTransNode is JObject mbTrans
                && mbTrans.children is Dictionary<string, JNode> mbDict)
            {
                if (mbDict.TryGetValue("caption", out JNode captionTrans) && captionTrans.value is string captionTransStr)
                    translatedCaption = captionTransStr;
                if (mbDict.TryGetValue("text", out JNode textTrans) && textTrans.value is string textTransStr)
                    translatedText = textTransStr;
            }
            if (formattingParams.Length < nTextParams)
            {
                MessageBox.Show($"While attempting to call ShowTranslatedMessageBox({JNode.StrToString(text, true)}, {JNode.StrToString(caption, true)}, {buttons}, {icon}, {nTextParams}, ...)\r\ngot {formattingParams.Length} formatting params, but expected {nTextParams}", "error in formatting for ShowTranslatedMessageBox", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return MessageBox.Show(translatedText, translatedCaption, buttons, icon);
            }
            int nCaptionParams = formattingParams.Length - nTextParams;
            object[] textParams = formattingParams.Take(nTextParams).ToArray(), captionParams = formattingParams.LazySlice(nTextParams).ToArray();
            string formattedText = nTextParams == 0 ? translatedText : TryTranslateWithFormatting(text, translatedText, textParams);
            string formattedCaption = nCaptionParams == 0 ? translatedCaption : TryTranslateWithFormatting(caption, translatedCaption, captionParams);
            return MessageBox.Show(formattedText, formattedCaption, buttons, icon);
        }

        public static string TryTranslateWithFormatting(string untranslated, string translated, params object[] formatParams)
        {
            try
            {
                return string.Format(translated, formatParams);
            }
            catch { }
            try
            {
                return string.Format(untranslated, formatParams);
            }
            catch
            {
                return untranslated;
            }
        }

        /// <summary>
        /// Used to translate the settings in <see cref="Settings"/>.<br></br>
        /// If there is no active translation file, return the propertyInfo's <see cref="DescriptionAttribute.Description"/>
        /// (which can be seen in the source code in the Description decorator of each setting).<br></br>
        /// If the propertyInfo's name is in @.settingsDescriptions of the active translation file,
        /// return @.settingsDescriptions[propertyInfo.Name] of the active translation file.
        /// </summary>
        public static string TranslateSettingsDescription(PropertyInfo propertyInfo)
        {
            if (propertyInfo is null)
                return "";
            if (translations is JObject jobj
                && jobj.TryGetValue("settingsDescriptions", out JNode settingsDescNode)
                && settingsDescNode is JObject settingsDescObj
                && settingsDescObj.TryGetValue(propertyInfo.Name, out JNode descNode)
                && descNode.value is string s)
            {
                return s;
            }
            if (propertyInfo.GetCustomAttributes(typeof(DescriptionAttribute), false).FirstOrDefault() is DescriptionAttribute description)
                return description.Description;
            return "";
        }

        #region message box and error translation
        public static string TranslateLintMessage(bool translated, JsonLintType lintType, string englishMessage)
        {
            if (translated
                && translations is JObject jobj
                && jobj.TryGetValue("jsonLint", out JNode lintTranslations) && lintTranslations is JObject lintTransObj
                && lintTransObj.TryGetValue(lintType.ToString(), out JNode problemTypeTransNode)
                && problemTypeTransNode.value is string s)
                return s;
            return englishMessage;
        }

        #endregion

        #region Form translation

        private struct ControlInfo
        {
            public Rectangle Bounds;   // in parent, before translation
            public Size ClientSize;    // before translation
            public bool Wraps;         // text originally spanned multiple lines
        }

        private class ReflowContext
        {
            public readonly Dictionary<Control, ControlInfo> Info = new Dictionary<Control, ControlInfo>();
            public readonly List<(Control ctrl, AnchorStyles anchor)> SavedAnchors = new List<(Control, AnchorStyles)>();
            public readonly List<Control> Suspended = new List<Control>();
        }

        public static void TranslateForm(Form form)
        {
            if (translations is JObject jobj
                && jobj.TryGetValue("forms", out JNode formsNode)
                && formsNode is JObject allFormsObj
                && allFormsObj.TryGetValue(form.Name, out JNode formNode)
                && formNode is JObject formObj && formObj.children is Dictionary<string, JNode> formDict)
            {
                if (formDict.TryGetValue("title", out JNode transTitle) && transTitle.value is string transStr)
                    form.Text = transStr;
                if (formDict.TryGetValue("controls", out JNode controlTransNode)
                    && controlTransNode is JObject controlTranslationsObj
                    && controlTranslationsObj.children is Dictionary<string, JNode> controlTranslations)
                {
                    var ctx = new ReflowContext();
                    Snapshot(form, ctx);                              // 1. BEFORE any text changes
                    TranslateControl(form, controlTranslations);      // 2. text only
                    form.ClientSize = Reflow(form, ctx);              // 3. layout (never smaller than current)
                    Finish(ctx);
                }
            }
        }

        /// <summary>
        /// Translate a control according to the logic described in "/translations/english.json5" (relative to the repo root)<br></br>
        /// and recursively translate any child controls.
        /// </summary>
        /// <param name="controlTranslations">The translations for all the controls in the form</param>
        private static void TranslateControl(Control ctrl, Dictionary<string, JNode> controlTranslations)
        {
            if (!(ctrl is Form) && controlTranslations.TryGetValue(ctrl.Name, out JNode ctrlNode))
            {
                if (ctrlNode.value is string s)
                    ctrl.Text = s;
                else if (ctrlNode is JObject ctrlObj && ctrlObj.children is Dictionary<string, JNode> ctrlDict)
                {
                    if (ctrl is CheckBox checkBox
                        && ctrlDict.TryGetValue("checked", out JNode checkedNode) && checkedNode.value is string checkedVal
                        && ctrlDict.TryGetValue("unchecked", out JNode uncheckedNode) && uncheckedNode.value is string uncheckedVal)
                    {
                        checkBox.Text = checkBox.Checked ? checkedVal : uncheckedVal;
                        checkBox.CheckedChanged += (object sender, EventArgs e) =>
                        {
                            checkBox.Text = checkBox.Checked ? checkedVal : uncheckedVal;
                        };
                    }
                    else if (ctrl is LinkLabel llbl
                        && ctrlDict.TryGetValue("text", out JNode textNode) && textNode.value is string textVal
                        && ctrlDict.TryGetValue("linkStart", out JNode linkStartNode) && linkStartNode.value is long linkStartVal
                        && ctrlDict.TryGetValue("linkLength", out JNode linkLengthNode) && linkLengthNode.value is long linkLengthVal)
                    {
                        llbl.Text = textVal;
                        llbl.LinkArea = new LinkArea(Convert.ToInt32(linkStartVal), Convert.ToInt32(linkLengthVal));
                    }
                }
                else if (ctrlNode is JArray ctrlArr && ctrlArr.children is List<JNode> ctrlList && ctrl is ComboBox comboBox)
                {
                    for (int ii = 0; ii < comboBox.Items.Count && ii < ctrlList.Count; ii++)
                    {
                        JNode translationII = ctrlList[ii];
                        if (translationII.value is string translationVal)
                        {
                            comboBox.Items[ii] = translationVal;
                        }
                    }
                    ResizeComboBoxToFitLongestOption(comboBox);
                }
            }
            foreach (Control child in ctrl.Controls)
                TranslateControl(child, controlTranslations);
        }

        /// <summary>
        /// Check if any child controls inside ctrl extend further right than the right edge of ctrl, or further down than the bottom of ctrl.<br></br>
        /// This method is <i>not recursive</i>; if you want to check sub-controls inside this control, you will need to 
        /// call it on those controls first.<br></br>
        /// If ctrl is already large enough, return the current height and width of the control.<br></br>
        /// Otherwise:<br></br>
        /// * if performResize, resize ctrl to make it large enough (adjustForBottomAnchored is only relevant here)<br></br>
        /// * return its new height and width.
        /// </summary>
        public static (int newWidth, int newHeight) ExpandToFitAllControls(Control ctrl, bool performResize, bool adjustForBottomAnchored)
        {
            int maxRight = 0, maxBottom = 0;
            int minTopOfBottomAnchored = int.MaxValue;
            var bottomAnchoredControls = new List<Control>();
            foreach (Control child in ctrl.Controls)
            {
                if (adjustForBottomAnchored && (child.Anchor & AnchorStyles.Bottom) == AnchorStyles.Bottom)
                {
                    minTopOfBottomAnchored = Math.Min(minTopOfBottomAnchored, child.Top);
                    bottomAnchoredControls.Add(child);
                }
                else
                {
                    maxRight = Math.Max(maxRight, child.Right);
                    maxBottom = Math.Max(maxBottom, child.Bottom);
                }
            }

            // Child coordinates are relative to the parent's CLIENT area, so compare against ClientSize,
            // not Width/Height (which include borders and the title bar for a Form).
            Size oldClient = ctrl.ClientSize;
            int padding = ctrl is Form ? 25 : 5;

            // Bottom-anchored controls are treated as extra "padding" at the bottom of the control,
            // because WinForms keeps a bottom-anchored control at a fixed distance from the bottom edge.
            int extraHeightForBottomAnchored = 0;
            if (bottomAnchoredControls.Count > 0)
                extraHeightForBottomAnchored = Math.Max(0, oldClient.Height - minTopOfBottomAnchored);

            bool needsWidth = maxRight > oldClient.Width;
            bool needsHeight = maxBottom + extraHeightForBottomAnchored > oldClient.Height;

            int newClientWidth = needsWidth ? maxRight + padding : oldClient.Width;
            int newClientHeight = needsHeight ? maxBottom + padding + extraHeightForBottomAnchored : oldClient.Height;

            if (!needsWidth && !needsHeight)
                return (ctrl.Width, ctrl.Height);

            if (performResize)
            {
                int heightDelta = newClientHeight - oldClient.Height;
                // Temporarily turn off the normal layout logic, because anchoring would otherwise
                // move controls when the parent is resized.
                ctrl.SuspendLayout();
                ctrl.ClientSize = new Size(newClientWidth, newClientHeight);
                foreach (Control child in bottomAnchoredControls)
                    child.Top += heightDelta;
                // Resume without performing the pending layout (which would shift anchored controls a second time).
                ctrl.ResumeLayout(false);
                return (ctrl.Width, ctrl.Height);
            }

            // Not resizing: report the outer size the control would have.
            return (ctrl.Width + (newClientWidth - oldClient.Width),
                    ctrl.Height + (newClientHeight - oldClient.Height));
        }

        public static void ResizeComboBoxToFitLongestOption(ComboBox comboBox)
        {
            int maxTranslationLen = 0;
            for (int ii = 0; ii < comboBox.Items.Count; ii++)
            {
                if (comboBox.Items[ii] is string s)
                {
                    int translationLen = TextRenderer.MeasureText(s, comboBox.Font).Width;
                    if (translationLen > maxTranslationLen)
                        maxTranslationLen = translationLen;
                }
            }
            if (maxTranslationLen > comboBox.DropDownWidth)
                comboBox.DropDownWidth = maxTranslationLen;
        }

        private static bool IsMeasurable(Control c)
            => (c is ButtonBase || c is Label) && !c.AutoSize && c.Controls.Count == 0;

        private static void Snapshot(Control ctrl, ReflowContext ctx)
        {
            // heuristic: a hand-sized control at least ~2 lines tall (or with explicit \n) wrapped in English
            // also, we won't wrap buttons because sometimes they are tall by default
            bool wraps = !(ctrl is Button) && IsMeasurable(ctrl) && (ctrl.Text.Contains('\n') || ctrl.Height >= 1.8 * ctrl.Font.Height);
            ctx.Info[ctrl] = new ControlInfo { Bounds = ctrl.Bounds, ClientSize = ctrl.ClientSize, Wraps = wraps };
            foreach (Control child in ctrl.Controls)
                Snapshot(child, ctx);
        }

        /// Lays out ctrl's children and returns the client size ctrl needs (never smaller than its current one).
        /// The caller is responsible for actually resizing ctrl.
        private static Size Reflow(Control container, ReflowContext ctx)
        {
            container.SuspendLayout();
            ctx.Suspended.Add(container);

            if (container is TabControl tabs)
            {
                int extraW = 0, extraH = 0;
                foreach (TabPage page in tabs.TabPages)
                {
                    Size req = Reflow(page, ctx);
                    extraW = Math.Max(extraW, req.Width - page.ClientSize.Width);
                    extraH = Math.Max(extraH, req.Height - page.ClientSize.Height);
                }
                return new Size(tabs.ClientSize.Width + extraW, tabs.ClientSize.Height + extraH);
            }

            var kids = container.Controls.Cast<Control>().ToList();
            if (kids.Count == 0)
                return container.ClientSize;

            bool freeLayout = !(container is TableLayoutPanel || container is FlowLayoutPanel)
                              && !(container is ScrollableControl sc && sc.AutoScroll);

            // 1. Desired size of each child (children reflow first, so containers know their required size)
            var rects = new Dictionary<Control, Rectangle>();
            foreach (Control kid in kids)
            {
                Size req = Reflow(kid, ctx);
                ControlInfo o = ctx.Info[kid];
                Size size = kid.Size;
                if (kid.Dock == DockStyle.None)
                {
                    size.Width += Math.Max(0, req.Width - kid.ClientSize.Width);
                    size.Height += Math.Max(0, req.Height - kid.ClientSize.Height);
                    if (IsMeasurable(kid))
                    {
                        if (o.Wraps) // keep the width, grow taller
                            size.Height = Math.Max(size.Height, kid.GetPreferredSize(new Size(size.Width, 0)).Height);
                        else         // single line: grow wider
                        {
                            int preferredWidth = kid.GetPreferredSize(Size.Empty).Width;
                            if (kid is ButtonBase && kid.Font.Bold)
                                // buttons with Bold text look better with more buffer
                                preferredWidth += kid.Font.Height;
                            size.Width = Math.Max(size.Width, preferredWidth);
                        }
                    }
                }
                rects[kid] = new Rectangle(o.Bounds.Location, size);
            }
            if (!freeLayout)
                return container.ClientSize; // let TableLayoutPanel / FlowLayoutPanel / scrolling panels do their own thing

            var movable = kids.Where(k => k.Dock == DockStyle.None).ToList();
            if (movable.Count == 0)
                return container.ClientSize;

            // 2. Resolve collisions, preserving the original gaps
            Push(movable, ctx, rects, horizontal: true);
            Push(movable, ctx, rects, horizontal: false);

            // 3. Apply (anchors are restored later, in Finish, after all containers have been resized)
            foreach (Control kid in movable)
            {
                if (kid.Anchor != (AnchorStyles.Top | AnchorStyles.Left))
                {
                    ctx.SavedAnchors.Add((kid, kid.Anchor));
                    kid.Anchor = AnchorStyles.Top | AnchorStyles.Left;
                }
                kid.Bounds = rects[kid];
            }

            // 4. Required size = new extent + the margins you originally hand-tuned
            ControlInfo oc = ctx.Info[container];
            int rightMargin = Math.Max(0, oc.ClientSize.Width - movable.Max(k => ctx.Info[k].Bounds.Right));
            int bottomMargin = Math.Max(0, oc.ClientSize.Height - movable.Max(k => ctx.Info[k].Bounds.Bottom));
            return new Size(
                Math.Max(container.ClientSize.Width, movable.Max(k => rects[k].Right) + rightMargin),
                Math.Max(container.ClientSize.Height, movable.Max(k => rects[k].Bottom) + bottomMargin));
        }

        /// If A was entirely before B along this axis in the ORIGINAL layout (and they share a row/column),
        /// then B must start at least (A's new end + the original gap). Processing in original order
        /// means pushes cascade automatically.
        private static void Push(List<Control> kids, ReflowContext ctx, Dictionary<Control, Rectangle> rects, bool horizontal)
        {
            int Start(Rectangle r) => horizontal ? r.Left : r.Top;
            int End(Rectangle r) => horizontal ? r.Right : r.Bottom;
            int CrossStart(Rectangle r) => horizontal ? r.Top : r.Left;
            int CrossEnd(Rectangle r) => horizontal ? r.Bottom : r.Right;

            var order = kids.OrderBy(k => Start(ctx.Info[k].Bounds)).ToList();
            for (int j = 0; j < order.Count; j++)
            {
                Control cj = order[j];
                Rectangle oj = ctx.Info[cj].Bounds;
                int pos = Start(oj);
                for (int i = 0; i < j; i++)
                {
                    Control ci = order[i];
                    Rectangle oi = ctx.Info[ci].Bounds;
                    // "same row" is judged on original positions for the horizontal pass,
                    // and on the already-updated horizontal positions for the vertical pass
                    Rectangle crossI = horizontal ? oi : rects[ci];
                    Rectangle crossJ = horizontal ? oj : rects[cj];
                    bool sharesLane = CrossStart(crossI) < CrossEnd(crossJ) && CrossStart(crossJ) < CrossEnd(crossI);
                    if (sharesLane && End(oi) <= Start(oj))
                        pos = Math.Max(pos, End(rects[ci]) + (Start(oj) - End(oi)));
                }
                Rectangle r = rects[cj];
                if (horizontal) r.X = pos; else r.Y = pos;
                rects[cj] = r;
            }
        }

        private static void Finish(ReflowContext ctx)
        {
            foreach (var (c, a) in ctx.SavedAnchors)
                c.Anchor = a;
            foreach (Control c in ctx.Suspended)
                c.ResumeLayout(false);
        }
        #endregion
    }
}
