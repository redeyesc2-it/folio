using System.Globalization;
using System.Text.Json;
using Folio.Core.Cloud;
using Folio.Core.Scanning;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Folio.App.Helpers;

/// <summary>
/// Tiny in-app localisation service. English, French and Arabic ship in the box;
/// the choice is remembered in %LocalAppData%\Folio\settings.json. XAML elements
/// opt in with <c>h:Loc.Key="some.key"</c> (text/content), <c>h:Loc.Placeholder</c>
/// or <c>h:Loc.Tip</c> and update live when the language changes.
/// </summary>
public static class Loc
{
    public const string English = "en";
    public const string French = "fr";
    public const string Arabic = "ar";

    private sealed record Entry(string En, string Fr, string Ar);

    private enum BindingKind
    {
        Text,
        Placeholder,
        Tip,
    }

    private sealed class Binding
    {
        public required WeakReference<FrameworkElement> Target { get; init; }
        public required string Key { get; init; }
        public required BindingKind Kind { get; init; }
    }

    private static readonly List<Binding> Bindings = new();

    // Letter-spacing (CharacterSpacing) looks broken with joined Arabic script; remember the
    // original value so tracking returns when switching back to English or French.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TextBlock, object> OriginalSpacing = new();

    private static readonly Dictionary<string, Entry> Strings = new(StringComparer.Ordinal)
    {
        // ───── Shell / sidebar ─────
        ["nav.studio"] = new("Studio", "Studio", "الاستوديو"),
        ["nav.library"] = new("Library", "Bibliothèque", "المكتبة"),
        ["side.recent"] = new("RECENT", "RÉCENTS", "الأخيرة"),
        ["side.recents_empty"] = new("Recent folios will appear here.", "Vos documents récents apparaîtront ici.", "ستظهر مستنداتك الأخيرة هنا."),
        ["side.nextcloud"] = new("Nextcloud", "Nextcloud", "Nextcloud"),
        ["side.gdrive"] = new("Google Drive", "Google Drive", "Google Drive"),
        ["cloud.status_off"] = new("Not connected", "Non connecté", "غير متصل"),
        ["cloud.status_on"] = new("Connected · {0}", "Connecté · {0}", "متصل · {0}"),
        ["lang.tip"] = new("Language", "Langue", "اللغة"),
        ["lang.en"] = new("English", "English", "English"),
        ["lang.fr"] = new("Français", "Français", "Français"),
        ["lang.ar"] = new("العربية", "العربية", "العربية"),
        ["appearance.tip"] = new("Appearance", "Apparence", "المظهر"),
        ["theme.light"] = new("Day", "Jour", "نهاري"),
        ["theme.dark"] = new("Night", "Nuit", "ليلي"),
        ["theme.light_tip"] = new("Day mode", "Mode jour", "الوضع النهاري"),
        ["theme.dark_tip"] = new("Night mode", "Mode nuit", "الوضع الليلي"),

        // ───── Common ─────
        ["title.editing"] = new("Editing", "Édition", "تحرير"),
        ["title.scanning_into"] = new("Scanning into “{0}”", "Numérisation vers « {0} »", "المسح إلى «{0}»"),
        ["dlg.ok"] = new("OK", "OK", "حسنًا"),
        ["dlg.cancel"] = new("Cancel", "Annuler", "إلغاء"),
        ["card.pages_one"] = new("1 page", "1 page", "صفحة واحدة"),
        ["card.pages_many"] = new("{0} pages", "{0} pages", "{0} صفحات"),
        ["card.edited_just_now"] = new("edited just now", "modifié à l'instant", "عُدّل للتو"),
        ["card.edited_min"] = new("edited {0} min ago", "modifié il y a {0} min", "عُدّل قبل {0} د"),
        ["card.edited_at"] = new("edited at {0}", "modifié à {0}", "عُدّل عند {0}"),
        ["card.edited_yesterday"] = new("edited yesterday", "modifié hier", "عُدّل أمس"),
        ["card.edited_day"] = new("edited {0}", "modifié {0}", "عُدّل {0}"),
        ["card.edited_date"] = new("edited {0}", "modifié le {0}", "عُدّل في {0}"),
        ["time.scan_default"] = new("Scan — {0}", "Numérisation — {0}", "مسح — {0}"),

        // ───── Studio ─────
        ["studio.scanner_label"] = new("SCANNER · WINDOWS WIA", "SCANNER · WINDOWS WIA", "الماسح الضوئي · WINDOWS WIA"),
        ["studio.device_searching"] = new("Looking for scanners…", "Recherche de scanners…", "جارٍ البحث عن ماسحات ضوئية…"),
        ["studio.device_checking"] = new("Checking what's connected", "Vérification des appareils connectés", "جارٍ التحقق من الأجهزة المتصلة"),
        ["studio.device_none"] = new("No scanner found", "Aucun scanner trouvé", "لم يتم العثور على ماسح ضوئي"),
        ["studio.device_none_meta"] = new("Connect a WIA scanner and refresh — or import images below.", "Connectez un scanner WIA puis actualisez — ou importez des images ci-dessous.", "صِل ماسحًا ضوئيًا بنظام WIA وحدّث القائمة — أو استورد الصور أدناه."),
        ["studio.device_ready"] = new("{0} · ready when you are", "{0} · prêt à scanner", "{0} · جاهز للمسح"),
        ["studio.device_unavailable"] = new("Scanner unavailable", "Scanner indisponible", "الماسح الضوئي غير متاح"),
        ["studio.device_unavailable_meta"] = new("Windows could not list the scanners on this PC. Check that the scanner is connected and its Windows driver is installed.", "Windows n'a pas pu répertorier les scanners de ce PC. Vérifiez que le scanner est connecté et que son pilote Windows est installé.", "تعذّر على Windows سرد الماسحات الضوئية على هذا الكمبيوتر. تأكد من توصيل الماسح ومن تثبيت برنامج التشغيل الخاص به."),
        ["studio.no_scanner_error"] = new("No WIA scanner was found. Check that it is switched on and connected, then refresh — or import images below.", "Aucun scanner WIA trouvé. Vérifiez qu'il est allumé et connecté, puis actualisez — ou importez des images ci-dessous.", "لم يتم العثور على ماسح ضوئي بنظام WIA. تأكد من تشغيله وتوصيله ثم حدّث القائمة — أو استورد الصور أدناه."),
        ["scanner.err_wia"] = new("Windows' scanner service (WIA) is not available. Install the scanner's Windows driver, then refresh.", "Le service de numérisation de Windows (WIA) n'est pas disponible. Installez le pilote Windows du scanner, puis actualisez.", "خدمة المسح الضوئي في Windows (WIA) غير متاحة. ثبّت برنامج تشغيل الماسح الخاص بـ Windows ثم حدّث القائمة."),
        ["scanner.err_not_found"] = new("That scanner is no longer connected. Refresh the list and try again.", "Ce scanner n'est plus connecté. Actualisez la liste et réessayez.", "لم يعد هذا الماسح متصلًا. حدّث القائمة وحاول مرة أخرى."),
        ["scanner.err_connect"] = new("Windows found the scanner but could not connect to it. Check that it is powered on and awake.", "Windows a trouvé le scanner mais n'a pas pu s'y connecter. Vérifiez qu'il est allumé et sorti de veille.", "عثر Windows على الماسح لكنه تعذّر عليه الاتصال به. تأكد من أنه قيد التشغيل وغير نائم."),
        ["scanner.err_feeder"] = new("The document feeder is not available or did not accept the setting. Check that paper is loaded, or choose Flatbed and try again.", "Le chargeur automatique n'est pas disponible ou a refusé le réglage. Vérifiez que du papier est chargé, ou choisissez À plat et réessayez.", "وحدة تغذية المستندات غير متاحة أو لم تقبل الإعداد. تأكد من وجود ورق محمّل، أو اختر المسطّح المسطح وحاول مرة أخرى."),
        ["scanner.err_flatbed"] = new("This scanner only has a document feeder. Choose Feeder and try again.", "Ce scanner ne dispose que d'un chargeur automatique. Choisissez Chargeur et réessayez.", "هذا الماسح يحتوي على وحدة تغذية مستندات فقط. اختر وحدة التغذية وحاول مرة أخرى."),
        ["scanner.err_no_item"] = new("The scanner did not expose a scanning function. Reinstall or update its Windows driver, then try again.", "Le scanner n'a pas exposé de fonction de numérisation. Réinstallez ou mettez à jour son pilote Windows, puis réessayez.", "لم يوفّر الماسح وظيفة مسح ضوئي. أعد تثبيت برنامج تشغيل Windows الخاص به أو حدّثه ثم حاول مرة أخرى."),
        ["scanner.err_jam"] = new("Paper is jammed in the scanner. Clear the feeder or flatbed, then try again.", "Le papier est coincé dans le scanner. Dégagez le chargeur ou la vitre, puis réessayez.", "هناك ورق عالق في الماسح. أزل الورق من وحدة التغذية أو المسطح ثم حاول مرة أخرى."),
        ["scanner.err_empty"] = new("No paper was detected in the document feeder. Load the pages and try again.", "Aucun papier n'a été détecté dans le chargeur. Chargez les pages et réessayez.", "لم يتم اكتشاف ورق في وحدة تغذية المستندات. حمّل الصفحات وحاول مرة أخرى."),
        ["scanner.err_paper"] = new("There is a paper problem in the scanner. Check the feeder or flatbed, then try again.", "Il y a un problème de papier dans le scanner. Vérifiez le chargeur ou la vitre, puis réessayez.", "هناك مشكلة في الورق داخل الماسح. تحقّق من وحدة التغذية أو المسطح ثم حاول مرة أخرى."),
        ["scanner.err_multifeed"] = new("More than one sheet was pulled through at once. Fan the pages, reload the feeder and try again.", "Plusieurs feuilles ont été entraînées en même temps. Éventaillez les pages, rechargez le chargeur et réessayez.", "تم سحب أكثر من ورقة في الوقت نفسه. افرز الصفحات وأعد تحميل وحدة التغذية وحاول مرة أخرى."),
        ["scanner.err_offline"] = new("The scanner is offline. Check that it is switched on and connected to the same network or USB port, then try again.", "Le scanner est hors ligne. Vérifiez qu'il est allumé et connecté au même réseau ou port USB, puis réessayez.", "الماسح غير متصل. تأكد من تشغيله ومن اتصاله بالشبكة نفسها أو بمنفذ USB ثم حاول مرة أخرى."),
        ["scanner.err_busy"] = new("The scanner is busy. Wait a moment for it to finish, then try again.", "Le scanner est occupé. Attendez un instant qu'il termine, puis réessayez.", "الماسح مشغول. انتظر لحظة حتى ينتهي ثم حاول مرة أخرى."),
        ["scanner.err_warming"] = new("The scanner is still warming up. Wait a few seconds, then try again.", "Le scanner est encore en chauffe. Attendez quelques secondes, puis réessayez.", "لا يزال الماسح قيد الإحماء. انتظر بضع ثوانٍ ثم حاول مرة أخرى."),
        ["scanner.err_intervention"] = new("The scanner needs attention on its panel before it can continue. Check its display or buttons, then try again.", "Le scanner attend une action sur son panneau pour continuer. Vérifiez son écran ou ses boutons, puis réessayez.", "يحتاج الماسح إلى إجراء على لوحته قبل المتابعة. تحقّق من شاشته أو أزراره ثم حاول مرة أخرى."),
        ["scanner.err_locked"] = new("Another program is using the scanner. Close it, then try again.", "Un autre programme utilise le scanner. Fermez-le, puis réessayez.", "أحد البرامج الأخرى يستخدم الماسح. أغلقه ثم حاول مرة أخرى."),
        ["scanner.err_cover"] = new("The scanner lid or cover is open. Close it, then try again.", "Le capot du scanner est ouvert. Fermez-le, puis réessayez.", "غطاء الماسح مفتوح. أغلقه ثم حاول مرة أخرى."),
        ["scanner.err_lamp"] = new("The scanner lamp is off or it is in sleep mode. Wake it up, then try again.", "La lampe du scanner est éteinte ou il est en veille. Réveillez-le, puis réessayez.", "مصباح الماسح مطفأ أو أنه في وضع السكون. أيقظه ثم حاول مرة أخرى."),
        ["scanner.err_comm"] = new("Windows lost contact with the scanner. Check the cable or network connection, then try again.", "Windows a perdu le contact avec le scanner. Vérifiez le câble ou la connexion réseau, puis réessayez.", "فقد Windows الاتصال بالماسح. تحقّق من الكابل أو اتصال الشبكة ثم حاول مرة أخرى."),
        ["scanner.err_driver"] = new("The scanner driver reported an error. Check that the scanner is switched on and not busy, then try again.", "Le pilote du scanner a signalé une erreur. Vérifiez que le scanner est allumé et disponible, puis réessayez.", "أبلغ برنامج تشغيل الماسح عن خطأ. تأكد من أن الماسح قيد التشغيل وغير مشغول ثم حاول مرة أخرى."),
        ["scanner.err_settings"] = new("The scanner rejected these scan settings. Try another resolution or colour mode.", "Le scanner a refusé ces réglages. Essayez une autre résolution ou un autre mode couleur.", "رفض الماسح إعدادات المسح هذه. جرّب دقة أخرى أو وضع ألوان آخر."),
        ["scanner.err_no_image"] = new("The scanner did not return a page. Make sure it is switched on, awake and connected; if you are using the feeder, check that paper is loaded.", "Le scanner n'a renvoyé aucune page. Vérifiez qu'il est allumé, sorti de veille et connecté ; avec le chargeur, vérifiez que du papier est chargé.", "لم يُرجع الماسح أي صفحة. تأكد من أنه قيد التشغيل وغير نائم ومتصل؛ وإذا كنت تستخدم وحدة التغذية فتحقّق من وجود ورق."),
        ["scanner.err_transfer"] = new("Windows could not hand the scanned image to Folio. Please try again.", "Windows n'a pas pu transmettre l'image numérisée à Folio. Veuillez réessayer.", "تعذّر على Windows تسليم الصورة الممسوحة إلى Folio. يُرجى المحاولة مرة أخرى."),
        ["studio.choose_scanner"] = new("Choose a scanner", "Choisir un scanner", "اختر ماسحًا ضوئيًا"),
        ["studio.refresh_tip"] = new("Refresh scanners", "Actualiser les scanners", "تحديث الماسحات الضوئية"),
        ["studio.resolution"] = new("RESOLUTION", "RÉSOLUTION", "الدقة"),
        ["studio.dpi_150"] = new("150 · Draft", "150 · Brouillon", "150 · مسودة"),
        ["studio.dpi_300"] = new("300 · Standard", "300 · Standard", "300 · قياسي"),
        ["studio.dpi_600"] = new("600 · Fine", "600 · Fine", "600 · دقيق"),
        ["studio.colour"] = new("COLOUR", "COULEUR", "اللون"),
        ["studio.color_full"] = new("Full colour", "Couleur", "ألوان كاملة"),
        ["studio.color_gray"] = new("Grayscale", "Niveaux de gris", "تدرّج رمادي"),
        ["studio.paper"] = new("SOURCE", "SOURCE", "المصدر"),
        ["studio.source_flatbed"] = new("Flatbed", "À plat", "مسطح"),
        ["studio.source_feeder"] = new("Document feeder", "Chargeur", "وحدة تغذية المستندات"),
        ["studio.scan_button"] = new("Scan a page", "Scanner une page", "امسح صفحة"),
        ["studio.scanning"] = new("Scanning your page…", "Numérisation de la page…", "جارٍ مسح صفحتك…"),
        ["studio.scanning_at"] = new("Scanning at {0} dpi…", "Numérisation à {0} ppp…", "جارٍ المسح بدقة {0} نقطة/بوصة…"),
        ["studio.scanning_hint"] = new("Lift the lid gently and give it a moment.", "Soulevez doucement le capot et patientez un instant.", "ارفع الغطاء بلطف وانتظر قليلًا."),
        ["studio.cancel"] = new("Cancel", "Annuler", "إلغاء"),
        ["studio.cancelling"] = new("Cancelling…", "Annulation…", "جارٍ الإلغاء…"),
        ["studio.import"] = new("Import images", "Importer des images", "استيراد صور"),
        ["studio.sample"] = new("Try a sample folio", "Essayer un exemple", "تجربة مستند نموذجي"),
        ["studio.continue_label"] = new("CONTINUE", "REPRENDRE", "متابعة"),
        ["studio.recent_count_none"] = new("Nothing here yet", "Rien pour l'instant", "لا شيء بعد"),
        ["studio.recent_count_latest"] = new("Latest {0} of {1}", "{0} derniers sur {1}", "أحدث {0} من {1}"),
        ["studio.recent_count_one"] = new("1 document", "1 document", "مستند واحد"),
        ["studio.recent_count_many"] = new("{0} documents", "{0} documents", "{0} مستندات"),
        ["studio.empty_title"] = new("No recent folios", "Aucun document récent", "لا توجد مستندات حديثة"),
        ["studio.empty_desc"] = new("Scanned and imported folios will appear here.", "Vos documents scannés et importés apparaîtront ici.", "ستظهر المستندات الممسوحة والمستوردة هنا."),
        ["studio.scan_exception"] = new("The scan could not be completed. {0}", "La numérisation n'a pas pu aboutir. {0}", "تعذّر إكمال المسح. {0}"),

        // ───── Library ─────
        ["library.title"] = new("Library", "Bibliothèque", "المكتبة"),
        ["library.search"] = new("Search folios…", "Rechercher des documents…", "ابحث في المستندات…"),
        ["library.open"] = new("Open", "Ouvrir", "فتح"),
        ["lib.count_none"] = new("Nothing saved yet", "Rien d'enregistré", "لم يُحفظ شيء بعد"),
        ["lib.count_one"] = new("1 folio on this PC", "1 document sur ce PC", "مستند واحد على هذا الكمبيوتر"),
        ["lib.count_many"] = new("{0} folios on this PC", "{0} documents sur ce PC", "{0} مستندات على هذا الكمبيوتر"),
        ["lib.count_filtered"] = new("{0} of {1} shown", "{0} sur {1} affichés", "{0} من {1} معروضة"),
        ["lib.empty_title"] = new("No folios yet", "Aucun document", "لا توجد مستندات بعد"),
        ["lib.empty_desc"] = new("Scan or import a document to get started.", "Scannez ou importez un document pour commencer.", "امسح مستندًا أو استورده للبدء."),
        ["lib.open_studio"] = new("Open Studio", "Ouvrir le studio", "افتح الاستوديو"),
        ["lib.sample"] = new("Try a sample folio", "Essayer un exemple", "تجربة مستند نموذجي"),
        ["lib.no_results"] = new("No results for “{0}”", "Aucun résultat pour « {0} »", "لا نتائج لـ «{0}»"),
        ["lib.no_results_sub"] = new("Try another search.", "Essayez une autre recherche.", "جرّب بحثًا آخر."),
        ["lib.clear_search"] = new("Clear search", "Effacer la recherche", "مسح البحث"),
        ["lib.delete_tip"] = new("Delete folio", "Supprimer le document", "حذف المستند"),

        // ───── Editor chrome ─────
        ["editor.title_placeholder"] = new("Untitled folio", "Document sans titre", "مستند بلا عنوان"),
        ["editor.save_saved"] = new("All changes saved", "Modifications enregistrées", "تم حفظ جميع التغييرات"),
        ["editor.save_saving"] = new("Saving changes…", "Enregistrement…", "جارٍ حفظ التغييرات…"),
        ["editor.save_failed"] = new("Couldn't save changes", "Échec de l'enregistrement", "تعذّر حفظ التغييرات"),
        ["editor.save_failed_toast"] = new("Couldn't save changes: {0}", "Échec de l'enregistrement : {0}", "تعذّر حفظ التغييرات: {0}"),
        ["editor.scan"] = new("Scan", "Scanner", "مسح"),
        ["editor.import"] = new("Import", "Importer", "استيراد"),
        ["editor.upload"] = new("Upload", "Envoyer", "رفع"),
        ["editor.uploading"] = new("Uploading…", "Envoi…", "جارٍ الرفع…"),
        ["editor.upload_tip"] = new("Upload PDF to cloud storage", "Envoyer le PDF vers le stockage cloud", "رفع PDF إلى التخزين السحابي"),
        ["editor.export"] = new("Export", "Exporter", "تصدير"),
        ["editor.back_tip"] = new("Back to Studio", "Retour au studio", "العودة إلى الاستوديو"),
        ["editor.pages"] = new("PAGES", "PAGES", "الصفحات"),
        ["editor.pages_one"] = new("1 page", "1 page", "صفحة واحدة"),
        ["editor.pages_many"] = new("{0} pages", "{0} pages", "{0} صفحات"),
        ["editor.drag_reorder"] = new("Drag to reorder", "Glisser pour réorganiser", "اسحب لإعادة الترتيب"),
        ["editor.page_of"] = new("Page {0} of {1}", "Page {0} sur {1}", "صفحة {0} من {1}"),
        ["editor.cropping_page"] = new("Cropping page {0}", "Recadrage de la page {0}", "قص الصفحة {0}"),
        ["editor.crop_hint"] = new("Drag the corners to frame your page.", "Faites glisser les coins pour cadrer la page.", "اسحب الزوايا لتأطير صفحتك."),
        ["editor.crop_apply"] = new("Apply crop", "Appliquer", "تطبيق القص"),
        ["editor.no_page"] = new("NO PAGE", "AUCUNE PAGE", "لا صفحة"),
        ["editor.inspector_page"] = new("PAGE {0} OF {1}", "PAGE {0} SUR {1}", "صفحة {0} من {1}"),

        // Inspector · finish
        ["editor.finish"] = new("FINISH", "RENDU", "المظهر"),
        ["editor.finish_original"] = new("Original", "Original", "أصلي"),
        ["editor.finish_original_sub"] = new("As scanned", "Tel quel", "كما مُسح"),
        ["editor.finish_clean"] = new("Clean", "Clair", "نظيف"),
        ["editor.finish_clean_sub"] = new("Paper bright", "Papier éclairci", "ورقة مضيئة"),
        ["editor.finish_gray"] = new("Gray", "Gris", "رمادي"),
        ["editor.finish_gray_sub"] = new("Soft mono", "Mono doux", "أحادي هادئ"),
        ["editor.finish_ink"] = new("Ink", "Encre", "حبر"),
        ["editor.finish_ink_sub"] = new("Crisp B&W", "N&B net", "أبيض وأسود حاد"),

        // Inspector · frame
        ["editor.frame"] = new("FRAME", "CADRE", "الإطار"),
        ["editor.rotate_left"] = new("Rotate left", "Pivoter à gauche", "تدوير لليسار"),
        ["editor.rotate_right"] = new("Rotate right", "Pivoter à droite", "تدوير لليمين"),
        ["editor.crop"] = new("Crop", "Recadrer", "قص"),
        ["editor.reset_edits"] = new("Reset edits", "Réinitialiser", "إعادة الضبط"),

        // Inspector · markup
        ["editor.markup"] = new("MARKUP", "ANNOTATIONS", "التحديد"),
        ["editor.tool_none"] = new("None", "Aucun", "بلا"),
        ["editor.tool_pen"] = new("Pen", "Stylo", "قلم"),
        ["editor.tool_highlighter"] = new("Highlighter", "Surligneur", "تظليل"),
        ["editor.colour"] = new("COLOUR", "COULEUR", "اللون"),
        ["editor.weight"] = new("WEIGHT", "ÉPAISSEUR", "السُمك"),
        ["editor.weight_fine"] = new("Fine", "Fin", "رفيع"),
        ["editor.weight_medium"] = new("Medium", "Moyen", "متوسط"),
        ["editor.weight_bold"] = new("Bold", "Épais", "سميك"),
        ["editor.undo_mark"] = new("Undo mark", "Annuler", "تراجع"),
        ["editor.clear_ink"] = new("Clear ink", "Effacer", "مسح الحبر"),
        ["editor.hint_pen"] = new("Pen — draw on the page", "Stylo — dessinez sur la page", "قلم — ارسم على الصفحة"),
        ["editor.hint_highlighter"] = new("Highlighter — drag across a line", "Surligneur — glissez sur une ligne", "تظليل — اسحب عبر السطر"),
        ["editor.color_ink"] = new("Ink", "Encre", "حبر"),
        ["editor.color_vermilion"] = new("Vermilion", "Vermillon", "قرمزي"),
        ["editor.color_harbour"] = new("Harbour blue", "Bleu port", "أزرق"),
        ["editor.color_moss"] = new("Moss", "Mousse", "أخضر"),

        // Inspector · page
        ["editor.page"] = new("PAGE", "PAGE", "الصفحة"),
        ["editor.move_earlier"] = new("Move earlier", "Avancer", "تقديم"),
        ["editor.move_later"] = new("Move later", "Reculer", "تأخير"),
        ["editor.delete_page"] = new("Delete page", "Supprimer", "حذف الصفحة"),

        // Stage messages
        ["editor.msg_no_preview"] = new("This page could not be previewed.", "Impossible d'afficher cette page.", "تعذّرت معاينة هذه الصفحة."),
        ["editor.msg_no_pages"] = new("This folio has no pages yet.\nScan or import one to begin.", "Ce document n'a pas encore de page.\nScannez ou importez-en une pour commencer.", "لا تحتوي هذه المجموعة على صفحات بعد.\nامسح صفحة أو استوردها للبدء."),

        // Badges
        ["badge.original"] = new("Original", "Original", "أصلي"),
        ["badge.clean"] = new("Clean", "Clair", "نظيف"),
        ["badge.gray"] = new("Gray", "Gris", "رمادي"),
        ["badge.ink"] = new("Ink", "Encre", "حبر"),
        ["badge.crop"] = new("Crop", "Recadré", "مقصوص"),
        ["badge.turned"] = new("Turned", "Pivoté", "مُدوَّر"),
        ["badge.marked"] = new("marked", "annoté", "محدد"),

        // Editor dialogs
        ["editor.reset_title"] = new("RESET PAGE", "RÉINITIALISER", "إعادة ضبط الصفحة"),
        ["editor.reset_q"] = new("Start page {0} over?", "Réinitialiser la page {0} ?", "إعادة ضبط الصفحة {0}؟"),
        ["editor.reset_msg"] = new("Rotation, crop, finish and all ink on this page will return to the original scan. Other pages are left alone.", "Rotation, recadrage, rendu et annotations de cette page seront effacés. Les autres pages ne changent pas.", "سيُلغى التدوير والقص والمظهر وكل الحبر في هذه الصفحة لتعود إلى المسح الأصلي. لن تتأثر الصفحات الأخرى."),
        ["editor.reset_confirm"] = new("Reset page", "Réinitialiser", "إعادة الضبط"),
        ["editor.clear_title"] = new("CLEAR MARKUP", "EFFACER LES ANNOTATIONS", "مسح التحديدات"),
        ["editor.clear_q"] = new("Clear all ink on page {0}?", "Effacer toutes les annotations de la page {0} ?", "مسح كل الحبر في الصفحة {0}؟"),
        ["editor.clear_msg"] = new("Every pen and highlighter stroke on this page will be removed. The scan itself is not changed.", "Tous les traits de stylo et de surligneur de cette page seront supprimés. Le scan reste intact.", "ستُحذف كل خطوط القلم والتظليل في هذه الصفحة. لن يتغير المسح نفسه."),
        ["editor.clear_confirm"] = new("Clear ink", "Effacer", "مسح الحبر"),
        ["editor.delete_folio_title"] = new("DELETE FOLIO", "SUPPRIMER", "حذف المستند"),
        ["editor.delete_folio_q"] = new("Delete this folio?", "Supprimer ce document ?", "حذف هذه المجموعة؟"),
        ["editor.delete_folio_only_msg"] = new("Page 01 is the only page in {0}. Deleting it removes the whole folio from your library. This cannot be undone.", "La page 01 est la seule page de {0}. La supprimer efface tout le document de la bibliothèque. Action irréversible.", "الصفحة 01 هي الوحيدة في {0}. حذفها يزيل المجموعة كاملة من المكتبة. لا يمكن التراجع."),
        ["editor.delete_folio_confirm"] = new("Delete folio", "Supprimer", "حذف المستند"),
        ["editor.remove_page_title"] = new("REMOVE PAGE", "SUPPRIMER LA PAGE", "حذف الصفحة"),
        ["editor.remove_page_q"] = new("Remove page {0}?", "Supprimer la page {0} ?", "حذف الصفحة {0}؟"),
        ["editor.remove_page_msg"] = new("The page and its edits are removed from this folio. The other pages stay just as they are.", "La page et ses modifications sont retirées du document. Les autres pages restent inchangées.", "ستُزال الصفحة وتعديلاتها من المجموعة. تبقى الصفحات الأخرى كما هي."),
        ["editor.remove_page_confirm"] = new("Remove page", "Supprimer", "حذف الصفحة"),
        ["editor.this_folio"] = new("this folio", "ce document", "هذه المجموعة"),

        // ───── Export sheet ─────
        ["export.title"] = new("Export", "Exporter", "تصدير"),
        ["export.close_tip"] = new("Close", "Fermer", "إغلاق"),
        ["export.summary"] = new("“{0}” · {1}", "« {0} » · {1}", "«{0}» · {1}"),
        ["export.format"] = new("FORMAT", "FORMAT", "الصيغة"),
        ["export.format_pdf"] = new("PDF document", "Document PDF", "مستند PDF"),
        ["export.format_png"] = new("PNG images", "Images PNG", "صور PNG"),
        ["export.format_jpg"] = new("JPG images", "Images JPG", "صور JPG"),
        ["export.type_png"] = new("PNG image", "Image PNG", "صورة PNG"),
        ["export.type_jpg"] = new("JPEG image", "Image JPEG", "صورة JPEG"),
        ["export.type_zip"] = new("Zip archive", "Archive ZIP", "أرشيف ZIP"),
        ["export.quality"] = new("QUALITY", "QUALITÉ", "الجودة"),
        ["export.q_high"] = new("High", "Haute", "عالية"),
        ["export.q_balanced"] = new("Balanced", "Équilibrée", "متوازنة"),
        ["export.q_compact"] = new("Compact", "Compacte", "مضغوطة"),
        ["export.q_high_note"] = new("Best detail · largest files", "Détail maximal · fichiers plus lourds", "أفضل تفاصيل · ملفات أكبر"),
        ["export.q_balanced_note"] = new("Everyday quality · sensible size", "Qualité courante · taille raisonnable", "جودة يومية · حجم معقول"),
        ["export.q_compact_note"] = new("Smallest files · easy to email", "Fichiers les plus légers · idéal e-mail", "أصغر ملفات · سهلة للإرسال"),
        ["export.pdf_size"] = new("PDF PAGE SIZE", "FORMAT DES PAGES PDF", "حجم صفحات PDF"),
        ["export.pdf_a4_fit"] = new("A4 · fit", "A4 · ajusté", "A4 · ملاءمة"),
        ["export.pdf_a4_full"] = new("A4 · full bleed", "A4 · plein cadre", "A4 · كامل"),
        ["export.pdf_match"] = new("Match scan", "Taille du scan", "حجم المسح"),
        ["export.pdf_a4_fit_note"] = new("A4 pages with a small, even margin around each scan.", "Pages A4 avec une petite marge uniforme autour de chaque scan.", "صفحات A4 بهوامش صغيرة ومتساوية حول كل مسح."),
        ["export.pdf_a4_full_note"] = new("A4 pages filled edge to edge by each scan.", "Pages A4 remplies bord à bord par chaque scan.", "صفحات A4 يملؤها المسح حتى الحواف."),
        ["export.pdf_match_note"] = new("Pages keep each scan's own proportions.", "Chaque page garde les proportions de son scan.", "تحتفظ الصفحات بأبعاد كل مسح."),
        ["export.include_markup"] = new("Include ink & highlighter", "Inclure les annotations", "تضمين الحبر والتظليل"),
        ["export.include_markup_note"] = new("Turn off to export the clean scan without pen or marker strokes.", "Désactivez pour exporter le scan sans traits de stylo ni de surligneur.", "أوقف الخيار لتصدير المسح النظيف دون خطوط القلم أو التظليل."),
        ["export.note_pdf"] = new("One {0} file · {1} · {2} · {3}.", "Un fichier {0} · {1} · {2} · {3}.", "ملف {0} واحد · {1} · {2} · {3}."),
        ["export.note_single"] = new("One {0} image at full resolution · {1}.", "Une image {0} en pleine résolution · {1}.", "صورة {0} واحدة بدقة كاملة · {1}."),
        ["export.note_zip"] = new("{0} as {1} files in one ZIP, numbered in page order · {2}.", "{0} en fichiers {1} dans un ZIP, numérotés dans l'ordre · {2}.", "{0} كملفات {1} داخل ملف ZIP واحد مرقّمة حسب الترتيب · {2}."),
        ["export.markup_included"] = new("markup included", "annotations incluses", "التحديدات مضمّنة"),
        ["export.markup_excluded"] = new("markup left out", "sans annotations", "دون تحديدات"),
        ["export.style_a4_fit"] = new("A4 pages with margins", "pages A4 avec marges", "صفحات A4 بهوامش"),
        ["export.style_a4_full"] = new("A4 full bleed", "pages A4 plein cadre", "صفحات A4 كاملة"),
        ["export.style_match"] = new("pages sized to each scan", "pages au format de chaque scan", "صفحات بأبعاد كل مسح"),
        ["export.confirm"] = new("Export {0}", "Exporter {0}", "تصدير {0}"),
        ["export.preparing"] = new("Preparing…", "Préparation…", "جارٍ التحضير…"),
        ["export.done_toast"] = new("Exported {0}", "Exporté : {0}", "تم التصدير: {0}"),
        ["export.failed_title"] = new("EXPORT FAILED", "ÉCHEC DE L'EXPORT", "فشل التصدير"),
        ["export.failed_q"] = new("That export didn't finish.", "L'export n'a pas abouti.", "لم يكتمل التصدير."),
        ["export.failed_msg"] = new("Couldn't build or save the file. Nothing was changed in your folio.\n\n{0}", "Impossible de créer ou d'enregistrer le fichier. Votre document n'a pas été modifié.\n\n{0}", "تعذّر إنشاء الملف أو حفظه. لم يتغير شيء في مجموعتك.\n\n{0}"),
        ["export.failed_back"] = new("Back to export", "Retour", "رجوع"),
        ["export.picker_title"] = new("COULDN'T OPEN SAVE DIALOG", "BOÎTE D'ENREGISTREMENT INDISPONIBLE", "تعذّر فتح نافذة الحفظ"),
        ["export.picker_q"] = new("Windows couldn't show the save dialog.", "Windows n'a pas pu afficher la boîte d'enregistrement.", "تعذّر على Windows إظهار نافذة الحفظ."),

        // ───── Shell dialogs & toasts ─────
        ["toast.library_failed"] = new("Couldn't refresh the library: {0}", "Impossible d'actualiser la bibliothèque : {0}", "تعذّر تحديث المكتبة: {0}"),
        ["dlg.not_found_eyebrow"] = new("FOLIO NOT FOUND", "DOCUMENT INTROUVABLE", "المستند غير موجود"),
        ["dlg.not_found_title"] = new("That folio isn't in your library.", "Ce document est introuvable.", "هذه المجموعة غير موجودة."),
        ["dlg.not_found_msg"] = new("It may have been moved or deleted outside Folio.", "Il a peut-être été déplacé ou supprimé en dehors de Folio.", "ربما نُقل أو حُذف من خارج Folio."),
        ["dlg.not_found_ok"] = new("Back to library", "Retour à la bibliothèque", "العودة إلى المكتبة"),
        ["toast.sample_ready"] = new("Sample folio ready", "Exemple prêt", "المستند النموذجي جاهز"),
        ["dlg.sample_fail_eyebrow"] = new("SAMPLE FAILED", "ÉCHEC DE L'EXEMPLE", "تعذّر إنشاء النموذج"),
        ["dlg.sample_fail_title"] = new("The sample folio couldn't be prepared.", "Impossible de préparer l'exemple.", "تعذّر تجهيز المستند النموذجي."),
        ["dlg.sample_fail_msg"] = new("Something got in the way while drawing the sample pages. Your library is unchanged.\n\n{0}", "Une erreur est survenue pendant la création des pages. Votre bibliothèque est inchangée.\n\n{0}", "حدث خطأ أثناء إنشاء الصفحات النموذجية. مكتبتك لم تتغير.\n\n{0}"),
        ["toast.imported_one"] = new("Image imported", "Image importée", "تم استيراد صورة"),
        ["toast.imported_many"] = new("{0} images imported", "{0} images importées", "تم استيراد {0} صور"),
        ["toast.page_added"] = new("Page added", "Page ajoutée", "تمت إضافة صفحة"),
        ["toast.pages_added"] = new("{0} pages added", "{0} pages ajoutées", "تمت إضافة {0} صفحات"),
        ["toast.page_added_to"] = new("Page added to “{0}”", "Page ajoutée à « {0} »", "تمت إضافة صفحة إلى «{0}»"),
        ["toast.scanned_saved"] = new("Scanned page saved to “{0}”", "Page numérisée enregistrée dans « {0} »", "تم حفظ الصفحة الممسوحة في «{0}»"),
        ["toast.folio_deleted"] = new("Folio deleted", "Document supprimé", "تم حذف المستند"),
        ["dlg.import_fail_eyebrow"] = new("IMPORT FAILED", "ÉCHEC DE L'IMPORT", "فشل الاستيراد"),
        ["dlg.import_fail_title"] = new("None of those files could be imported.", "Aucun de ces fichiers n'a pu être importé.", "تعذّر استيراد أي من هذه الملفات."),
        ["dlg.import_fail_types"] = new("Use JPG, PNG, BMP, TIFF, GIF or WebP images.", "Utilisez des images JPG, PNG, BMP, TIFF, GIF ou WebP.", "استخدم صورًا بصيغ JPG أو PNG أو BMP أو TIFF أو GIF أو WebP."),
        ["dlg.import_save_title"] = new("The imported pages couldn't be saved.", "Impossible d'enregistrer les pages importées.", "تعذّر حفظ الصفحات المستوردة."),
        ["dlg.skipped_eyebrow"] = new("SOME FILES SKIPPED", "FICHIERS IGNORÉS", "ملفات تم تخطيها"),
        ["dlg.skipped_title"] = new("{0} of {1} files couldn't be read.", "{0} fichiers sur {1} n'ont pas pu être lus.", "تعذّرت قراءة {0} من أصل {1} ملفات."),
        ["dlg.skipped_rest_import"] = new("The rest of your images were imported and saved.", "Les autres images ont été importées et enregistrées.", "تم استيراد بقية الصور وحفظها."),
        ["dlg.skipped_rest_added"] = new("The other images were added to this folio.", "Les autres images ont été ajoutées à ce document.", "أُضيفت الصور الأخرى إلى هذه المجموعة."),
        ["dlg.got_it"] = new("Got it", "Compris", "حسنًا"),
        ["dlg.scan_fail_eyebrow"] = new("SCAN NOT SAVED", "SCAN NON ENREGISTRÉ", "لم يُحفظ المسح"),
        ["dlg.scan_fail_title"] = new("The page arrived, but couldn't be filed.", "La page est arrivée, mais n'a pas pu être enregistrée.", "وصلت الصفحة لكن تعذّر حفظها."),
        ["dlg.scan_fail_msg"] = new("Folio received the scan from Windows, but saving it to the library failed. Check free disk space and try again.\n\n{0}", "Folio a reçu le scan de Windows, mais son enregistrement dans la bibliothèque a échoué. Vérifiez l'espace disque et réessayez.\n\n{0}", "استلم Folio المسح من Windows لكن حفظه في المكتبة فشل. تحقق من المساحة الحرة وحاول مجددًا.\n\n{0}"),
        ["dlg.delete_folio_eyebrow"] = new("DELETE FOLIO", "SUPPRIMER LE DOCUMENT", "حذف المستند"),
        ["dlg.delete_folio_q"] = new("Delete {0}?", "Supprimer {0} ?", "حذف {0}؟"),
        ["dlg.delete_folio_msg"] = new("The folio and all its pages will be removed from this PC. This cannot be undone.", "Le document et toutes ses pages seront supprimés de ce PC. Action irréversible.", "ستُزال المجموعة وكل صفحاتها من هذا الكمبيوتر. لا يمكن التراجع."),
        ["dlg.delete_folio_confirm"] = new("Delete folio", "Supprimer", "حذف المستند"),
        ["dlg.delete_fail_eyebrow"] = new("COULDN'T DELETE", "SUPPRESSION IMPOSSIBLE", "تعذّر الحذف"),
        ["dlg.delete_fail_title"] = new("That folio couldn't be removed.", "Impossible de supprimer ce document.", "تعذّر حذف هذه المجموعة."),
        ["dlg.delete_fail_tail"] = new("It may be open in another program. Close it and try again.", "Il est peut-être ouvert dans un autre programme. Fermez-le puis réessayez.", "ربما هو مفتوح في برنامج آخر. أغلقه ثم حاول مجددًا."),
        ["dlg.picker_fail_eyebrow"] = new("COULDN'T OPEN FILES", "IMPOSSIBLE D'OUVRIR LES FICHIERS", "تعذّر فتح الملفات"),
        ["dlg.picker_fail_title"] = new("Windows couldn't show your files.", "Windows n'a pas pu afficher vos fichiers.", "تعذّر على Windows إظهار ملفاتك."),

        // ───── Cloud storage ─────
        ["cloud.title"] = new("Cloud storage", "Stockage cloud", "التخزين السحابي"),
        ["cloud.tab_nextcloud"] = new("Nextcloud", "Nextcloud", "Nextcloud"),
        ["cloud.tab_drive"] = new("Google Drive", "Google Drive", "Google Drive"),
        ["cloud.settings_title"] = new("Nextcloud", "Nextcloud", "Nextcloud"),
        ["cloud.settings_tip"] = new("Nextcloud settings", "Paramètres Nextcloud", "إعدادات Nextcloud"),
        ["drive.settings_tip"] = new("Google Drive settings", "Paramètres Google Drive", "إعدادات Google Drive"),
        ["cloud.server"] = new("SERVER URL", "URL DU SERVEUR", "عنوان الخادم"),
        ["cloud.server_ph"] = new("https://cloud.example.com", "https://cloud.exemple.fr", "https://cloud.example.com"),
        ["cloud.username"] = new("USERNAME", "NOM D'UTILISATEUR", "اسم المستخدم"),
        ["cloud.username_ph"] = new("Nextcloud username", "Identifiant Nextcloud", "اسم مستخدم Nextcloud"),
        ["cloud.password"] = new("APP PASSWORD", "MOT DE PASSE D'APPLICATION", "كلمة مرور التطبيق"),
        ["cloud.password_ph"] = new("App password", "Mot de passe d'application", "كلمة مرور التطبيق"),
        ["cloud.folder"] = new("TARGET FOLDER", "DOSSIER CIBLE", "المجلد الهدف"),
        ["cloud.folder_ph"] = new("Folio", "Folio", "Folio"),
        ["cloud.folder_note"] = new("Subfolder inside your Nextcloud files.", "Sous-dossier dans vos fichiers Nextcloud.", "مجلد فرعي داخل ملفات Nextcloud."),
        ["cloud.auto"] = new("Upload after each scan", "Envoyer après chaque scan", "الرفع بعد كل عملية مسح"),
        ["cloud.password_hint"] = new("Create an app password in Nextcloud under Settings → Security.", "Créez un mot de passe d'application dans Nextcloud, rubrique Paramètres → Sécurité.", "أنشئ كلمة مرور تطبيق في Nextcloud من الإعدادات ← الأمان."),
        ["cloud.folder_saved"] = new("SAVED FOLDERS", "DOSSIERS ENREGISTRÉS", "المجلدات المحفوظة"),
        ["cloud.folder_available"] = new("FOLDERS ON NEXTCLOUD", "DOSSIERS SUR NEXTCLOUD", "المجلدات على Nextcloud"),
        ["drive.folder_available"] = new("FOLDERS ON GOOGLE DRIVE", "DOSSIERS SUR GOOGLE DRIVE", "المجلدات على Google Drive"),
        ["cloud.saved_empty"] = new("Folders you send to will appear here.", "Les dossiers de destination apparaîtront ici.", "ستظهر هنا المجلدات التي ترسل إليها."),
        ["cloud.folders_empty"] = new("No folders found.", "Aucun dossier trouvé.", "لم يتم العثور على مجلدات."),
        ["cloud.folders_loading"] = new("Loading folders…", "Chargement des dossiers…", "جارٍ تحميل المجلدات…"),
        ["cloud.folders_need_nextcloud"] = new("Enter your Nextcloud details to load folders.", "Renseignez vos identifiants Nextcloud pour charger les dossiers.", "أدخل بيانات Nextcloud لتحميل المجلدات."),
        ["drive.folders_need_signin"] = new("Sign in with Google to load folders.", "Connectez-vous avec Google pour charger les dossiers.", "سجّل الدخول عبر Google لتحميل المجلدات."),
        ["cloud.folders_failed"] = new("Couldn't load folders: {0}", "Impossible de charger les dossiers : {0}", "تعذّر تحميل المجلدات: {0}"),
        ["cloud.refresh"] = new("Refresh", "Actualiser", "تحديث"),
        ["cloud.test"] = new("Test", "Tester", "اختبار"),
        ["cloud.save"] = new("Save", "Enregistrer", "حفظ"),
        ["cloud.testing"] = new("Testing…", "Test en cours…", "جارٍ الاختبار…"),
        ["cloud.test_ok"] = new("Connected as {0}.", "Connecté en tant que {0}.", "تم الاتصال باسم {0}."),
        ["cloud.test_fail"] = new("Connection failed: {0}", "Échec de la connexion : {0}", "فشل الاتصال: {0}"),
        ["cloud.enter_details"] = new("Enter server, username and app password.", "Renseignez le serveur, l'utilisateur et le mot de passe.", "أدخل الخادم واسم المستخدم وكلمة المرور."),
        ["cloud.invalid_url"] = new("That doesn't look like a valid server URL.", "URL de serveur invalide.", "عنوان الخادم غير صالح."),
        ["cloud.saved_toast"] = new("Cloud settings saved", "Paramètres cloud enregistrés", "تم حفظ إعدادات التخزين السحابي"),
        ["cloud.uploading_toast"] = new("Uploading “{0}” to {1}…", "Envoi de « {0} » vers {1}…", "جارٍ رفع «{0}» إلى {1}…"),
        ["cloud.uploaded_toast"] = new("Uploaded “{0}” to {1}", "« {0} » envoyé vers {1}", "تم رفع «{0}» إلى {1}"),
        ["cloud.upload_failed_title"] = new("UPLOAD FAILED", "ÉCHEC DE L'ENVOI", "فشل الرفع"),
        ["cloud.upload_failed_q"] = new("“{0}” couldn't be uploaded.", "Impossible d'envoyer « {0} ».", "تعذّر رفع «{0}»."),
        ["cloud.upload_failed_msg"] = new("{0}\n\nThe folio is unchanged and still saved on this PC.", "{0}\n\nLe document est inchangé et reste enregistré sur ce PC.", "{0}\n\nالمجموعة دون تغيير وما زالت محفوظة على هذا الكمبيوتر."),
        ["cloud.not_setup_eyebrow"] = new("CLOUD STORAGE", "STOCKAGE CLOUD", "التخزين السحابي"),
        ["cloud.not_setup_title"] = new("No cloud destination", "Aucune destination cloud", "لا توجد وجهة سحابية"),
        ["cloud.not_setup_both_msg"] = new("Set up Nextcloud or Google Drive to upload documents straight from Folio.", "Configurez Nextcloud ou Google Drive pour envoyer vos documents directement depuis Folio.", "أعد إعداد Nextcloud أو Google Drive لرفع المستندات مباشرة من Folio."),
        ["cloud.not_setup_q"] = new("{0} isn't set up yet.", "{0} n'est pas encore configuré.", "لم يتم إعداد {0} بعد."),
        ["cloud.not_setup_msg"] = new("Set up {0} to upload documents straight from Folio.", "Configurez {0} pour envoyer vos documents directement depuis Folio.", "أعد إعداد {0} لرفع المستندات مباشرة من Folio."),
        ["cloud.setup_now"] = new("Set up", "Configurer", "إعداد"),
        ["cloud.err_not_configured"] = new("Enter server, username and app password.", "Renseignez le serveur, l'utilisateur et le mot de passe.", "أدخل الخادم واسم المستخدم وكلمة المرور."),
        ["cloud.err_invalid_url"] = new("That doesn't look like a valid server URL.", "URL de serveur invalide.", "عنوان الخادم غير صالح."),
        ["cloud.err_auth"] = new("Nextcloud rejected the username or app password.", "Nextcloud a refusé l'utilisateur ou le mot de passe d'application.", "رفض Nextcloud اسم المستخدم أو كلمة مرور التطبيق."),
        ["cloud.err_not_found"] = new("The Nextcloud server or WebDAV endpoint wasn't found.", "Serveur Nextcloud ou point d'accès WebDAV introuvable.", "لم يُعثر على خادم Nextcloud أو نقطة WebDAV."),
        ["cloud.err_server"] = new("Nextcloud returned an error ({0}).", "Nextcloud a renvoyé une erreur ({0}).", "أعاد Nextcloud خطأ ({0})."),
        ["cloud.err_webpage"] = new("The address opened a web page instead of the Nextcloud server. Use the server's base address, like https://cloud.example.com", "L'adresse a ouvert une page web au lieu du serveur Nextcloud. Utilisez l'adresse de base du serveur, par exemple https://cloud.exemple.fr", "فتح العنوان صفحة ويب بدل خادم Nextcloud. استخدم العنوان الأساسي للخادم، مثل https://cloud.example.com"),
        ["cloud.err_network"] = new("Couldn't reach the server. Check the address and your connection.", "Impossible de joindre le serveur. Vérifiez l'adresse et la connexion.", "تعذّر الوصول إلى الخادم. تحقق من العنوان والاتصال."),
        ["cloud.err_certificate"] = new("The server's certificate couldn't be verified.", "Le certificat du serveur n'a pas pu être vérifié.", "تعذّر التحقق من شهادة الخادم."),
        ["cloud.save_failed"] = new("Couldn't save settings: {0}", "Impossible d'enregistrer les paramètres : {0}", "تعذّر حفظ الإعدادات: {0}"),

        // ───── Google Drive ─────
        ["drive.client_id"] = new("OAUTH CLIENT ID", "ID CLIENT OAUTH", "معرّف عميل OAuth"),
        ["drive.client_id_ph"] = new("Google OAuth client ID", "ID client OAuth Google", "معرّف عميل Google OAuth"),
        ["drive.client_secret"] = new("OAUTH CLIENT SECRET", "SECRET CLIENT OAUTH", "سر عميل OAuth"),
        ["drive.client_secret_ph"] = new("Client secret (if issued)", "Secret client (si fourni)", "سر العميل (إن وُجد)"),
        ["drive.client_hint"] = new("Create an OAuth client (Desktop app) in Google Cloud Console with the Google Drive API enabled.", "Créez un client OAuth (Application de bureau) dans Google Cloud Console avec l'API Google Drive activée.", "أنشئ عميل OAuth (تطبيق سطح مكتب) في Google Cloud Console مع تفعيل Google Drive API."),
        ["drive.account"] = new("GOOGLE ACCOUNT", "COMPTE GOOGLE", "حساب Google"),
        ["drive.not_signed_in"] = new("Not signed in", "Non connecté", "لم يتم تسجيل الدخول"),
        ["drive.signed_in"] = new("Signed in as {0}", "Connecté en tant que {0}", "تم تسجيل الدخول باسم {0}"),
        ["drive.account_fallback"] = new("Google account", "Compte Google", "حساب Google"),
        ["drive.sign_in"] = new("Sign in with Google", "Se connecter avec Google", "تسجيل الدخول عبر Google"),
        ["drive.sign_out"] = new("Sign out", "Se déconnecter", "تسجيل الخروج"),
        ["drive.signing_in"] = new("Waiting for browser sign-in…", "En attente de connexion dans le navigateur…", "في انتظار تسجيل الدخول في المتصفح…"),
        ["drive.folder_note"] = new("Folder path inside My Drive. Missing folders are created on upload.", "Chemin du dossier dans Mon Drive. Les dossiers manquants sont créés lors de l'envoi.", "مسار المجلد داخل My Drive. تُنشأ المجلدات المفقودة عند الرفع."),
        ["drive.err_not_configured"] = new("Enter your Google OAuth client ID.", "Saisissez votre ID client OAuth Google.", "أدخل معرّف عميل Google OAuth."),
        ["drive.err_invalid_client"] = new("Google rejected the OAuth client ID or secret.", "Google a refusé l'ID client ou le secret OAuth.", "رفض Google معرّف عميل OAuth أو سره."),
        ["drive.err_not_signed_in"] = new("Sign in with Google first.", "Connectez-vous d'abord avec Google.", "سجّل الدخول عبر Google أولًا."),
        ["drive.err_denied"] = new("Google sign-in was cancelled.", "La connexion à Google a été annulée.", "تم إلغاء تسجيل الدخول عبر Google."),
        ["drive.err_auth"] = new("Google rejected the sign-in. Sign in again.", "Google a refusé la connexion. Reconnectez-vous.", "رفض Google تسجيل الدخول. سجّل الدخول مجددًا."),
        ["drive.err_forbidden"] = new("Google Drive denied access. Check that the Google Drive API is enabled for this client.", "Google Drive a refusé l'accès. Vérifiez que l'API Google Drive est activée pour ce client.", "رفض Google Drive الوصول. تحقق من تفعيل Google Drive API لهذا العميل."),
        ["drive.err_not_found"] = new("That Google Drive item wasn't found.", "Cet élément Google Drive est introuvable.", "لم يُعثر على هذا العنصر في Google Drive."),
        ["drive.err_server"] = new("Google Drive returned an error ({0}).", "Google Drive a renvoyé une erreur ({0}).", "أعاد Google Drive خطأ ({0})."),
        ["drive.err_network"] = new("Couldn't reach Google Drive. Check your connection.", "Impossible de joindre Google Drive. Vérifiez votre connexion.", "تعذّر الوصول إلى Google Drive. تحقق من اتصالك."),
        ["drive.err_certificate"] = new("Google's certificate couldn't be verified.", "Le certificat de Google n'a pas pu être vérifié.", "تعذّر التحقق من شهادة Google."),
        ["drive.err_timeout"] = new("Google sign-in timed out. Try again.", "La connexion à Google a expiré. Réessayez.", "انتهت مهلة تسجيل الدخول عبر Google. حاول مجددًا."),

        // ───── Upload destination chooser ─────
        ["upload.title"] = new("Upload PDF", "Envoyer le PDF", "رفع PDF"),
        ["upload.destination"] = new("DESTINATION", "DESTINATION", "الوجهة"),
        ["upload.action"] = new("Upload", "Envoyer", "رفع"),
    };

    private static string _language = English;

    public static event Action? LanguageChanged;

    public static string Language => _language;

    public static bool IsRtl => _language == Arabic;

    public static CultureInfo Culture => _language switch
    {
        French => CultureInfo.GetCultureInfo("fr-FR"),
        Arabic => CultureInfo.GetCultureInfo("ar"),
        _ => CultureInfo.GetCultureInfo("en-US"),
    };

    private static string SettingsFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Folio");

    private static string SettingsPath => Path.Combine(SettingsFolder, "settings.json");

    public static void Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(SettingsPath));
                if (doc.RootElement.TryGetProperty("language", out JsonElement value))
                {
                    _language = Normalize(value.GetString());
                }
            }
        }
        catch
        {
            _language = English;
        }
    }

    public static void SetLanguage(string? language)
    {
        string next = Normalize(language);
        if (next == _language)
        {
            return;
        }

        _language = next;
        Save();

        foreach (Binding binding in Bindings.ToList())
        {
            if (binding.Target.TryGetTarget(out FrameworkElement? target))
            {
                Apply(target, binding.Key, binding.Kind);
            }
            else
            {
                Bindings.Remove(binding);
            }
        }

        LanguageChanged?.Invoke();
    }

    private static void Save()
    {
        // settings.json holds both the language and the day/night appearance.
        ThemeManager.Save();
    }

    public static string Normalize(string? language)
    {
        string value = (language ?? string.Empty).Trim().ToLowerInvariant();
        if (value.StartsWith("fr", StringComparison.Ordinal))
        {
            return French;
        }

        if (value.StartsWith("ar", StringComparison.Ordinal))
        {
            return Arabic;
        }

        return English;
    }

    public static string T(string key) =>
        Strings.TryGetValue(key, out Entry? entry)
            ? _language switch { French => entry.Fr, Arabic => entry.Ar, _ => entry.En }
            : key;

    public static string F(string key, params object?[] args) =>
        string.Format(CultureInfo.InvariantCulture, T(key), args);

    /// <summary>Translates the Core badge label ("Ink · marked", "Original", …).</summary>
    public static string Badge(string raw)
    {
        const string markedSuffix = " \u00B7 marked";
        bool marked = raw.EndsWith(markedSuffix, StringComparison.Ordinal);
        string stem = marked ? raw[..^markedSuffix.Length] : raw;
        string key = stem switch
        {
            "Clean" => "badge.clean",
            "Gray" => "badge.gray",
            "Ink" => "badge.ink",
            "Crop" => "badge.crop",
            "Turned" => "badge.turned",
            _ => "badge.original",
        };

        string label = T(key);
        return marked ? label + " \u00B7 " + T("badge.marked") : label;
    }

    /// <summary>Localised description of a scanner failure, chosen by the exception's category.</summary>
    public static string ScannerError(ScannerException error)
    {
        ArgumentNullException.ThrowIfNull(error);
        string? key = error.Kind switch
        {
            ScannerErrorKind.WiaUnavailable => "scanner.err_wia",
            ScannerErrorKind.DeviceNotFound => "scanner.err_not_found",
            ScannerErrorKind.ConnectFailed => "scanner.err_connect",
            ScannerErrorKind.FeederUnavailable => "scanner.err_feeder",
            ScannerErrorKind.FlatbedUnavailable => "scanner.err_flatbed",
            ScannerErrorKind.NoScanItem => "scanner.err_no_item",
            ScannerErrorKind.PaperJam => "scanner.err_jam",
            ScannerErrorKind.PaperEmpty => "scanner.err_empty",
            ScannerErrorKind.PaperProblem => "scanner.err_paper",
            ScannerErrorKind.MultiFeed => "scanner.err_multifeed",
            ScannerErrorKind.Offline => "scanner.err_offline",
            ScannerErrorKind.Busy => "scanner.err_busy",
            ScannerErrorKind.WarmingUp => "scanner.err_warming",
            ScannerErrorKind.UserIntervention => "scanner.err_intervention",
            ScannerErrorKind.DeviceLocked => "scanner.err_locked",
            ScannerErrorKind.CoverOpen => "scanner.err_cover",
            ScannerErrorKind.LampOff => "scanner.err_lamp",
            ScannerErrorKind.Communication => "scanner.err_comm",
            ScannerErrorKind.DriverError => "scanner.err_driver",
            ScannerErrorKind.InvalidSettings => "scanner.err_settings",
            ScannerErrorKind.NoImage => "scanner.err_no_image",
            ScannerErrorKind.TransferFailed => "scanner.err_transfer",
            _ => null,
        };

        return key is null ? error.Message : T(key);
    }

    /// <summary>Localised description of a Nextcloud failure.</summary>
    public static string CloudError(NextcloudException error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error.Kind switch
        {
            NextcloudErrorKind.NotConfigured => T("cloud.err_not_configured"),
            NextcloudErrorKind.InvalidUrl => T("cloud.err_invalid_url"),
            NextcloudErrorKind.Authentication => T("cloud.err_auth"),
            NextcloudErrorKind.NotFound => T("cloud.err_not_found"),
            NextcloudErrorKind.Certificate => T("cloud.err_certificate"),
            NextcloudErrorKind.Server when error.StatusCode == 405 => T("cloud.err_webpage"),
            NextcloudErrorKind.Server => F("cloud.err_server", error.StatusCode?.ToString(CultureInfo.InvariantCulture) ?? "?"),
            _ => T("cloud.err_network"),
        };
    }

    /// <summary>Localised description of a Google Drive failure.</summary>
    public static string GoogleDriveError(GoogleDriveException error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error.Kind switch
        {
            GoogleDriveErrorKind.NotConfigured => T("drive.err_not_configured"),
            GoogleDriveErrorKind.InvalidClient => T("drive.err_invalid_client"),
            GoogleDriveErrorKind.NotSignedIn => T("drive.err_not_signed_in"),
            GoogleDriveErrorKind.AuthDenied => T("drive.err_denied"),
            GoogleDriveErrorKind.Authentication => T("drive.err_auth"),
            GoogleDriveErrorKind.Forbidden => T("drive.err_forbidden"),
            GoogleDriveErrorKind.NotFound => T("drive.err_not_found"),
            GoogleDriveErrorKind.Certificate => T("drive.err_certificate"),
            GoogleDriveErrorKind.Timeout => T("drive.err_timeout"),
            GoogleDriveErrorKind.Server => F("drive.err_server", error.StatusCode?.ToString(CultureInfo.InvariantCulture) ?? "?"),
            _ => T("drive.err_network"),
        };
    }

    // ───────────────────────────── XAML attached properties ─────────────────────────────

    public static readonly DependencyProperty KeyProperty = DependencyProperty.RegisterAttached(
        "Key",
        typeof(string),
        typeof(Loc),
        new PropertyMetadata(null, OnKeyChanged));

    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.RegisterAttached(
        "Placeholder",
        typeof(string),
        typeof(Loc),
        new PropertyMetadata(null, OnPlaceholderChanged));

    public static readonly DependencyProperty TipProperty = DependencyProperty.RegisterAttached(
        "Tip",
        typeof(string),
        typeof(Loc),
        new PropertyMetadata(null, OnTipChanged));

    public static string? GetKey(DependencyObject obj) => (string?)obj.GetValue(KeyProperty);

    public static void SetKey(DependencyObject obj, string? value) => obj.SetValue(KeyProperty, value);

    public static string? GetPlaceholder(DependencyObject obj) => (string?)obj.GetValue(PlaceholderProperty);

    public static void SetPlaceholder(DependencyObject obj, string? value) => obj.SetValue(PlaceholderProperty, value);

    public static string? GetTip(DependencyObject obj) => (string?)obj.GetValue(TipProperty);

    public static void SetTip(DependencyObject obj, string? value) => obj.SetValue(TipProperty, value);

    private static void OnKeyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        Register(d, e.NewValue, BindingKind.Text);

    private static void OnPlaceholderChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        Register(d, e.NewValue, BindingKind.Placeholder);

    private static void OnTipChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        Register(d, e.NewValue, BindingKind.Tip);

    private static void Register(DependencyObject d, object? newValue, BindingKind kind)
    {
        if (d is not FrameworkElement element)
        {
            return;
        }

        Bindings.RemoveAll(b => b.Kind == kind && (!b.Target.TryGetTarget(out FrameworkElement? t) || ReferenceEquals(t, element)));
        if (newValue is string key && key.Length > 0)
        {
            Bindings.Add(new Binding { Target = new WeakReference<FrameworkElement>(element), Key = key, Kind = kind });
            Apply(element, key, kind);
        }
    }

    private static void Apply(FrameworkElement element, string key, BindingKind kind)
    {
        string value = T(key);
        switch (kind)
        {
            case BindingKind.Placeholder:
                switch (element)
                {
                    case TextBox box:
                        box.PlaceholderText = value;
                        break;
                    case PasswordBox password:
                        password.PlaceholderText = value;
                        break;
                    case ComboBox combo:
                        combo.PlaceholderText = value;
                        break;
                }

                break;

            case BindingKind.Tip:
                ToolTipService.SetToolTip(element, value);
                if (element is ButtonBase or TextBox)
                {
                    AutomationProperties.SetName(element, value);
                }

                break;

            default:
                switch (element)
                {
                    case TextBlock textBlock:
                        textBlock.Text = value;
                        if (IsRtl)
                        {
                            if (!OriginalSpacing.TryGetValue(textBlock, out object? _))
                            {
                                OriginalSpacing.Add(textBlock, textBlock.CharacterSpacing);
                            }

                            textBlock.CharacterSpacing = 0;
                        }
                        else if (OriginalSpacing.TryGetValue(textBlock, out object? original))
                        {
                            textBlock.CharacterSpacing = (int)original;
                            OriginalSpacing.Remove(textBlock);
                        }

                        break;
                    case ButtonBase button when button.Content is null || button.Content is string:
                        button.Content = value;
                        AutomationProperties.SetName(button, value);
                        break;
                }

                break;
        }
    }
}
