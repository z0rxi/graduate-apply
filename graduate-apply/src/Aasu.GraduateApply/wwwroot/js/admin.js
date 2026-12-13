/* =====================================================================
 * AASU Graduate Admissions — Staff portal (admin.html AR · admin-en.html EN)
 *
 * Layout: navy sidebar (logo, menu search, collapsible groups), top bar (collapse, language,
 * page title, notifications, signed-in user) and the page:
 *   #/applications      search fields · Search / Clear fields / Export to Excel · drag-and-drop
 *                       sort cards · "Show N entries" · table · pages
 *   #/applications/42   one application: details, documents and their review, the workflow panel (the actions
 *                       the server says this person may take now, each with its own form), evaluations,
 *                       interviews, decision and offer, conditions, notes and the timeline
 *   #/overview          headline figures, applications per workflow stage, programs
 *   #/staff             staff accounts and their roles (system administrators)
 *
 * Data comes from the ASP.NET back end (/api/admin/*); staff sign in with their own account.
 * Needs js/graduate-apply.js loaded first (window.GA_SHARED: labels, programs, helpers, api()).
 * ===================================================================== */
(() => {
    'use strict';
    const root = document.getElementById('ga-admin');
    const G = window.GA_SHARED;
    if (!root || !G) return;
    const { T, LANG, IS_EN, esc, fmtDay, fmtStamp, fmtTime, fmtSize, optLabel, programById, COLLEGES, PROGRAMS, TESTS, REQ, greSummary, otherSummary, docList, api } = G;

    const STR = {
        en: {
            org: 'Abdullah Al Salem University',
            portal: 'Graduate Admissions',
            menu: 'Main menu',
            menuSearch: 'Search the menu',
            menuSearchPh: 'Search',
            menuNone: 'No menu items match.',
            groups: { admissions: 'Graduate Admissions', settings: 'System Settings', links: 'Links' },
            nav: { overview: 'Overview', applications: 'Applications', newApps: 'New applications', staff: 'Staff accounts', portal: 'Applicant portal' },
            titles: { overview: 'Overview', applications: 'Applications', detail: 'Application details', staff: 'Staff accounts' },
            collapse: 'Collapse the menu', expand: 'Expand the menu', openMenu: 'Open the menu',
            lang: 'العربية',
            theme: 'Dark mode',
            hello: 'Welcome',
            roles: { AdmissionOfficer: 'Admission officer', AdmissionSupervisor: 'Admission supervisor', AcademicReviewer: 'Academic reviewer', DepartmentHead: 'Department head', Interviewer: 'Interviewer', AdmissionsCommittee: 'Admissions committee', Registrar: 'Registrar', SystemAdministrator: 'System administrator', Admin: 'Administrator', Reviewer: 'Reviewer' },
            signOut: 'Sign out',
            notifications: 'Notifications',
            notifTitle: 'New applications',
            notifEmpty: 'No new applications.',
            notifAll: 'Show all new applications',
            notifCount: (n) => (n === 1 ? '1 new application' : `${n} new applications`),
            signInTitle: 'Staff sign-in',
            signInLead: 'Graduate Admissions · application review',
            userName: 'Username',
            password: 'Password',
            signIn: 'Sign in',
            signingIn: 'Signing in…',
            err: {
                signInError: 'The username or password is incorrect.',
                locked: 'Too many unsuccessful attempts. Wait 15 minutes and try again.',
                tooMany: 'Too many requests. Wait a minute and try again.',
                network: 'The server could not be reached. Check your connection and try again.',
                required: 'This field is required.',
                sessionEnded: 'Your session has ended. Please sign in again.',
            },
            serverDown: 'The staff portal is not available right now.',
            retry: 'Try again',
            filtersTitle: 'Search applications',
            f: { q: 'Search', qPh: 'Name, reference, Civil ID, email or phone', program: 'Program', status: 'Application status', screening: 'Initial screening', studyMode: 'Study mode', gender: 'Gender', nationality: 'Nationality', gpaMin: 'GPA from', gpaMax: 'GPA to', from: 'Submitted from', to: 'Submitted to' },
            any: 'All',
            statuses: { new: 'New (not yet opened)', verification: 'Verification', academic: 'Academic review', interview: 'Interview', committee: 'Committee review', pending: 'Awaiting decision (any stage)', decided: 'Decided', accepted: 'Accepted', rejected: 'Not accepted', offer: 'Offer answered or expired', enrolled: 'Enrolled', withdrawn: 'Withdrawn' },
            screenings: { meets: 'Meets the minimum', below: 'Below the minimum' },
            search: 'Search',
            clear: 'Clear fields',
            export: 'Export to Excel',
            exporting: 'Exporting…',
            exportFailed: 'The export failed. Please try again.',
            sortTitle: 'Sorting',
            sortAvailable: 'Available sorting',
            sortActive: 'Active sorting',
            sortHint: 'First card = highest priority',
            sortDrop: 'Drag cards here to sort',
            sortReset: 'Reset sorting',
            sortKeys: { gpa: 'Bachelor’s GPA', lang: 'English test score', gradYear: 'Graduation year', submitted: 'Submission date', name: 'Name', civilId: 'Civil ID', email: 'Email' },
            asc: 'ascending',
            desc: 'descending',
            sortAdd: (k) => `Sort by ${k}`,
            sortDir: (k, d) => `${k}, ${d}. Change direction`,
            sortRemove: (k) => `Stop sorting by ${k}`,
            sortMoved: (k, n) => `${k} is now sort priority ${n}.`,
            sortHelp: 'Click a card to add it, or drag it. In the active sorting, the left and right arrow keys change a card’s priority.',
            sortUpdated: 'Sorting updated.',
            show: 'Show',
            entries: 'entries',
            showing: (a, b, n) => `Showing ${a} to ${b} of ${n} entries`,
            none: 'No applications match these filters.',
            loading: 'Loading…',
            loadFailed: 'The applications could not be loaded.',
            cols: { number: 'Request no.', status: 'Application status', applicant: 'Applicant details', academic: 'Academic details', actions: 'Actions' },
            numberSort: (d) => `Sort by request number, ${d}`,
            k: { status: 'Application status', screening: 'Initial screening', name: 'Name', email: 'Email', nationality: 'Nationality', mobile: 'Phone', gender: 'Gender', civilId: 'Civil ID', program: 'Program', college: 'College', studyMode: 'Study mode', gpa: 'GPA', lang: 'English test', gradYear: 'Graduation year' },
            belowMin: 'Below minimum',
            view: (n) => `View the application of ${n}`,
            viewShort: 'View',
            prev: 'Previous',
            next: 'Next',
            pages: 'Pages',
            meets: 'Meets minimum',
            below: 'Below minimum',
            back: 'Back to applications',
            submittedOn: (d) => `Submitted ${d}`,
            sections: { personal: 'Personal information', academic: 'Academic & language', docs: 'Documents', review: 'Review', history: 'History' },
            email: 'Email',
            confirm: 'Confirm',
            cancel: 'Cancel',
            saved: 'Saved.',
            actionFailed: 'The change could not be saved. Please try again.',
            openDoc: 'View',
            downloadDoc: 'Download',
            extraTranscript: 'Transferred-course transcript',
            autofill: { demo: 'Read automatically (demo values)', ok: 'Read automatically', failed: 'Could not be read automatically' },
            fromSignup: 'Uploaded at sign-up',
            by: 'by',
            declarations: 'Declarations',
            declAll: 'All four declarations accepted',
            notFound: 'This application was not found.',
            kpi: { submitted: 'Submitted applications', pending: 'Awaiting decision', accepted: 'Accepted', rejected: 'Not accepted', meets: 'Meet the minimum GPA and English score', drafts: 'Drafts not yet submitted' },
            stagesTitle: 'Awaiting a decision, by workflow stage',
            stagesSub: 'Select a stage to see its applications.',
            stageBar: (s, n, p) => `${s}: ${n} ${n === 1 ? 'application' : 'applications'} (${p}% of those awaiting a decision)`,
            stagesEmpty: 'No applications are awaiting a decision.',
            programsTitle: 'Programs',
            pcols: { program: 'Program', seats: 'Seats', submitted: 'Submitted', pending: 'Awaiting decision', accepted: 'Accepted', rejected: 'Not accepted', meets: 'Meet minimum', avgGpa: 'Average GPA' },
            recentTitle: 'Latest applications',
            showAll: 'Show all applications',
            staffAdd: 'Add staff member',
            staffCols: { name: 'Name', userName: 'Username', role: 'Roles', status: 'Status', lastSignIn: 'Last sign-in', actions: 'Actions' },
            active: 'Active',
            inactive: 'Deactivated',
            never: 'Never',
            edit: 'Edit',
            you: '(you)',
            sf: { displayName: 'Full name', userName: 'Username', userNameHint: '3–40 characters: lowercase letters, digits, dot, dash or underscore. Cannot be changed later.', role: 'Role', password: 'Password', newPassword: 'New password (optional)', passwordHint: 'At least 10 characters, including a letter and a digit.', active: 'Account active', save: 'Save', create: 'Create account', select: 'Select…', roles: 'Roles', rolesHint: 'A person can hold several roles. System administrators do not make admission decisions unless they also hold a decision role.', email: 'Work email (optional)', civilId: 'Civil ID (optional)', civilIdHint: 'Used to stop staff from handling their own or a relative’s application.', maxWorkload: 'Maximum open applications (optional, 0 = no limit)', available: 'Available for new assignments', scoped: 'limited to' },
            staffErr: { userNameFormat: 'Use 3–40 lowercase letters, digits, dot, dash or underscore.', userNameTaken: 'This username is already in use.', required: 'This field is required.', staffPasswordRule: 'At least 10 characters, including a letter and a digit.', choose: 'Please select an option.', notSelf: 'You cannot remove your own administrator role or deactivate your own account.', emailFormat: 'Enter a valid email address.', civilFormat: 'A Civil ID has 12 digits.', range: 'Enter a number from 0 to 1000.', invalid: 'This value is not valid.' },
            staffSelfNote: 'Changing your own password signs you out. Sign in again with the new password.',
            staffSaved: 'Staff account saved.',
            forbidden: 'Only system administrators can manage staff accounts.',
        },
        ar: {
            org: 'جامعة عبدالله السالم',
            portal: 'القبول في الدراسات العليا',
            menu: 'القائمة الرئيسية',
            menuSearch: 'ابحث في القائمة',
            menuSearchPh: 'بحث',
            menuNone: 'لا توجد عناصر مطابقة.',
            groups: { admissions: 'القبول في الدراسات العليا', settings: 'إعدادات النظام', links: 'روابط' },
            nav: { overview: 'لوحة المعلومات', applications: 'طلبات الالتحاق', newApps: 'الطلبات الجديدة', staff: 'حسابات الموظفين', portal: 'بوابة المتقدمين' },
            titles: { overview: 'لوحة المعلومات', applications: 'طلبات الالتحاق', detail: 'تفاصيل الطلب', staff: 'حسابات الموظفين' },
            collapse: 'طي القائمة', expand: 'توسيع القائمة', openMenu: 'فتح القائمة',
            lang: 'English',
            theme: 'الوضع الداكن',
            hello: 'مرحبًا',
            roles: { AdmissionOfficer: 'موظف القبول', AdmissionSupervisor: 'مشرف القبول', AcademicReviewer: 'مقيّم أكاديمي', DepartmentHead: 'رئيس القسم', Interviewer: 'محاوِر', AdmissionsCommittee: 'لجنة القبول', Registrar: 'المسجّل', SystemAdministrator: 'مسؤول النظام', Admin: 'مسؤول النظام', Reviewer: 'مراجع' },
            signOut: 'تسجيل الخروج',
            notifications: 'التنبيهات',
            notifTitle: 'طلبات جديدة',
            notifEmpty: 'لا توجد طلبات جديدة.',
            notifAll: 'عرض جميع الطلبات الجديدة',
            notifCount: (n) => `${n} ${n === 1 ? 'طلب جديد' : n === 2 ? 'طلبان جديدان' : n <= 10 ? 'طلبات جديدة' : 'طلبًا جديدًا'}`,
            signInTitle: 'دخول الموظفين',
            signInLead: 'القبول في الدراسات العليا · مراجعة الطلبات',
            userName: 'اسم المستخدم',
            password: 'كلمة المرور',
            signIn: 'تسجيل الدخول',
            signingIn: 'جارٍ تسجيل الدخول…',
            err: {
                signInError: 'اسم المستخدم أو كلمة المرور غير صحيحة.',
                locked: 'محاولات غير ناجحة كثيرة. انتظر 15 دقيقة ثم حاول مرة أخرى.',
                tooMany: 'طلبات كثيرة. انتظر دقيقة ثم حاول مرة أخرى.',
                network: 'تعذّر الاتصال بالخادم. تحقق من اتصالك وحاول مرة أخرى.',
                required: 'هذا الحقل مطلوب.',
                sessionEnded: 'انتهت جلستك. يُرجى تسجيل الدخول مرة أخرى.',
            },
            serverDown: 'بوابة الموظفين غير متاحة حاليًا.',
            retry: 'إعادة المحاولة',
            filtersTitle: 'البحث في الطلبات',
            f: { q: 'بحث', qPh: 'الاسم أو الرقم المرجعي أو الرقم المدني أو البريد أو الهاتف', program: 'البرنامج', status: 'حالة الطلب', screening: 'الفرز الأولي', studyMode: 'نظام الدراسة', gender: 'الجنس', nationality: 'الجنسية', gpaMin: 'المعدل من', gpaMax: 'المعدل إلى', from: 'تاريخ التقديم من', to: 'تاريخ التقديم إلى' },
            any: 'الكل',
            statuses: { new: 'جديد (لم يُفتح بعد)', verification: 'التدقيق', academic: 'التقييم الأكاديمي', interview: 'المقابلة', committee: 'لجنة القبول', pending: 'بانتظار القرار (كل المراحل)', decided: 'صدر القرار', accepted: 'مقبول', rejected: 'غير مقبول', offer: 'تم الرد على العرض أو انتهى', enrolled: 'مسجّل', withdrawn: 'منسحب' },
            screenings: { meets: 'يستوفي الحد الأدنى', below: 'أقل من الحد الأدنى' },
            search: 'بحث',
            clear: 'تفريغ الحقول',
            export: 'تصدير لإكسل',
            exporting: 'جارٍ التصدير…',
            exportFailed: 'تعذّر التصدير. يُرجى المحاولة مرة أخرى.',
            sortTitle: 'الترتيب',
            sortAvailable: 'الترتيب المتاح',
            sortActive: 'الترتيب الفعّال',
            sortHint: 'البطاقة الأولى = الأولوية الأعلى',
            sortDrop: 'اسحب البطاقات هنا للترتيب',
            sortReset: 'إعادة الترتيب',
            sortKeys: { gpa: 'معدل البكالوريوس', lang: 'درجة اختبار اللغة', gradYear: 'سنة التخرج', submitted: 'تاريخ التقديم', name: 'الاسم', civilId: 'الرقم المدني', email: 'البريد الإلكتروني' },
            asc: 'تصاعدي',
            desc: 'تنازلي',
            sortAdd: (k) => `الترتيب حسب ${k}`,
            sortDir: (k, d) => `${k}، ${d}. تغيير الاتجاه`,
            sortRemove: (k) => `إزالة الترتيب حسب ${k}`,
            sortMoved: (k, n) => `${k} الآن في أولوية الترتيب ${n}.`,
            sortHelp: 'انقر على البطاقة لإضافتها أو اسحبها. في الترتيب الفعّال، تغيّر مفاتيح الأسهم يمينًا ويسارًا أولوية البطاقة.',
            sortUpdated: 'تم تحديث الترتيب.',
            show: 'عرض',
            entries: 'سجلات',
            showing: (a, b, n) => `عرض ${a} إلى ${b} من أصل ${n} سجل`,
            none: 'لا توجد طلبات مطابقة لهذه المعايير.',
            loading: 'جارٍ التحميل…',
            loadFailed: 'تعذّر تحميل الطلبات.',
            cols: { number: 'رقم الطلب', status: 'حالة الطلب', applicant: 'بيانات مقدم الطلب', academic: 'البيانات الأكاديمية', actions: 'إجراءات' },
            numberSort: (d) => `الترتيب حسب رقم الطلب، ${d}`,
            k: { status: 'حالة الطلب', screening: 'الفرز الأولي', name: 'الاسم', email: 'البريد', nationality: 'الجنسية', mobile: 'الهاتف', gender: 'الجنس', civilId: 'الرقم المدني', program: 'البرنامج', college: 'الكلية', studyMode: 'نظام الدراسة', gpa: 'المعدل', lang: 'اختبار اللغة', gradYear: 'سنة التخرج' },
            belowMin: 'أقل من الحد الأدنى',
            view: (n) => `عرض طلب ${n}`,
            viewShort: 'عرض',
            prev: 'السابق',
            next: 'التالي',
            pages: 'الصفحات',
            meets: 'يستوفي الحد الأدنى',
            below: 'أقل من الحد الأدنى',
            back: 'العودة إلى الطلبات',
            submittedOn: (d) => `قُدّم في ${d}`,
            sections: { personal: 'البيانات الشخصية', academic: 'البيانات الأكاديمية واللغة', docs: 'المستندات', review: 'المراجعة', history: 'سجل الإجراءات' },
            email: 'البريد الإلكتروني',
            confirm: 'تأكيد',
            cancel: 'إلغاء',
            saved: 'تم الحفظ.',
            actionFailed: 'تعذّر حفظ التغيير. يُرجى المحاولة مرة أخرى.',
            openDoc: 'عرض',
            downloadDoc: 'تنزيل',
            extraTranscript: 'كشف درجات مقررات معادلة',
            autofill: { demo: 'قُرئ تلقائيًا (قيم تجريبية)', ok: 'قُرئ تلقائيًا', failed: 'تعذّرت قراءته تلقائيًا' },
            fromSignup: 'رُفع عند إنشاء الحساب',
            by: 'بواسطة',
            declarations: 'الإقرارات',
            declAll: 'وافق المتقدم على الإقرارات الأربعة',
            notFound: 'لم يُعثر على هذا الطلب.',
            kpi: { submitted: 'طلبات مقدّمة', pending: 'بانتظار القرار', accepted: 'مقبول', rejected: 'غير مقبول', meets: 'يستوفون الحد الأدنى للمعدل واللغة', drafts: 'مسودات لم تُقدَّم بعد' },
            stagesTitle: 'الطلبات بانتظار القرار حسب مرحلة المسار',
            stagesSub: 'اختر مرحلة لعرض طلباتها.',
            stageBar: (s, n, p) => `${s}: ${n} ${n === 1 ? 'طلب' : 'طلبات'} (${p}% من الطلبات بانتظار القرار)`,
            stagesEmpty: 'لا توجد طلبات بانتظار القرار.',
            programsTitle: 'البرامج',
            pcols: { program: 'البرنامج', seats: 'المقاعد', submitted: 'مقدّمة', pending: 'بانتظار القرار', accepted: 'مقبول', rejected: 'غير مقبول', meets: 'يستوفون الحد الأدنى', avgGpa: 'متوسط المعدل' },
            recentTitle: 'أحدث الطلبات',
            showAll: 'عرض جميع الطلبات',
            staffAdd: 'إضافة موظف',
            staffCols: { name: 'الاسم', userName: 'اسم المستخدم', role: 'الأدوار', status: 'الحالة', lastSignIn: 'آخر دخول', actions: 'إجراءات' },
            active: 'نشط',
            inactive: 'موقوف',
            never: 'لم يسجّل الدخول',
            edit: 'تعديل',
            you: '(أنت)',
            sf: { displayName: 'الاسم الكامل', userName: 'اسم المستخدم', userNameHint: 'من 3 إلى 40 حرفًا: أحرف إنجليزية صغيرة أو أرقام أو نقطة أو شرطة. لا يمكن تغييره لاحقًا.', role: 'الصلاحية', password: 'كلمة المرور', newPassword: 'كلمة مرور جديدة (اختياري)', passwordHint: '10 أحرف على الأقل، منها حرف ورقم.', active: 'الحساب نشط', save: 'حفظ', create: 'إنشاء الحساب', select: 'اختر…', roles: 'الأدوار', rolesHint: 'يمكن أن يحمل الموظف أكثر من دور. لا يصدر مسؤول النظام قرارات القبول إلا إذا مُنح دورًا يخوّله ذلك.', email: 'البريد الإلكتروني للعمل (اختياري)', civilId: 'الرقم المدني (اختياري)', civilIdHint: 'يُستخدم لمنع الموظف من معالجة طلبه أو طلب أحد أقاربه.', maxWorkload: 'الحد الأقصى للطلبات المفتوحة (اختياري، 0 = بلا حد)', available: 'متاح لإسناد طلبات جديدة', scoped: 'مقصور على' },
            staffErr: { userNameFormat: 'استخدم من 3 إلى 40 حرفًا إنجليزيًا صغيرًا أو أرقامًا أو نقطة أو شرطة.', userNameTaken: 'اسم المستخدم مستخدم من قبل.', required: 'هذا الحقل مطلوب.', staffPasswordRule: '10 أحرف على الأقل، منها حرف ورقم.', choose: 'يُرجى اختيار أحد الخيارات.', notSelf: 'لا يمكنك إزالة دور مسؤول النظام عن نفسك أو إيقاف حسابك.', emailFormat: 'أدخل بريدًا إلكترونيًا صحيحًا.', civilFormat: 'الرقم المدني 12 رقمًا.', range: 'أدخل رقمًا من 0 إلى 1000.', invalid: 'القيمة غير صحيحة.' },
            staffSelfNote: 'تغيير كلمة مرورك يسجّل خروجك، ثم تسجّل الدخول بكلمة المرور الجديدة.',
            staffSaved: 'تم حفظ حساب الموظف.',
            forbidden: 'إدارة حسابات الموظفين متاحة لمسؤولي النظام فقط.',
        },
    };
    const A = STR[LANG];
    /* ---------- workflow (statuses, actions and their forms) ---------- */
    const STATUS_LABELS = {
        Draft: ['مسودة', 'Draft'], Submitted: ['تم التقديم', 'Submitted'], UnderVerification: ['قيد التدقيق', 'Under verification'],
        ActionRequired: ['مطلوب إجراء', 'Action required'], Resubmitted: ['أعيد التقديم', 'Resubmitted'], Verified: ['تم التدقيق', 'Verified'],
        AcademicReview: ['التقييم الأكاديمي', 'Academic review'], InterviewRequired: ['مطلوب مقابلة', 'Interview required'],
        InterviewScheduled: ['تم تحديد موعد المقابلة', 'Interview scheduled'], InterviewCompleted: ['اكتملت المقابلة', 'Interview completed'],
        DepartmentReview: ['مراجعة القسم', 'Department review'], CommitteeReview: ['مراجعة لجنة القبول', 'Committee review'],
        Accepted: ['مقبول', 'Accepted'], ConditionallyAccepted: ['مقبول بشروط', 'Conditionally accepted'], Waitlisted: ['قائمة الانتظار', 'Waitlisted'],
        Rejected: ['غير مقبول', 'Not accepted'], OfferAccepted: ['تم قبول العرض', 'Offer accepted'], OfferDeclined: ['تم رفض العرض', 'Offer declined'],
        OfferExpired: ['انتهت مهلة العرض', 'Offer expired'], Withdrawn: ['منسحب', 'Withdrawn'], Enrolled: ['مسجّل', 'Enrolled'],
    };
    const statusLabel = (s) => (STATUS_LABELS[s] ? STATUS_LABELS[s][IS_EN ? 1 : 0] : s);
    const STATUS_TONE = {
        Draft: 'neutral', Submitted: 'stage0', UnderVerification: 'stage1', ActionRequired: 'below', Resubmitted: 'stage1', Verified: 'stage1',
        AcademicReview: 'stage2', InterviewRequired: 'stage2', InterviewScheduled: 'stage2', InterviewCompleted: 'stage2', DepartmentReview: 'stage2',
        CommitteeReview: 'stage3', Waitlisted: 'stage3', Accepted: 'accepted', ConditionallyAccepted: 'accepted', OfferAccepted: 'accepted',
        Enrolled: 'accepted', Rejected: 'rejected', OfferDeclined: 'neutral', OfferExpired: 'neutral', Withdrawn: 'neutral',
    };
    const WF_STR = {
        en: {
            title: 'Workflow',
            officer: 'Admission officer',
            unassigned: 'Not assigned yet',
            seats: (t, c) => (c === null || c === undefined ? `${t} seats taken (no limit)` : `${t} of ${c} seats taken`),
            waitlist: (r, n) => `Waitlist position ${r} of ${n}`,
            actions: 'What you can do now',
            noActions: 'There is nothing for you to do at this stage.',
            reasons: {
                documentsNotApproved: 'waiting until every required document is approved or waived', evaluationsPending: 'waiting for the reviewers’ evaluations',
                recommendationRequired: 'waiting for the department recommendation', interviewRequired: 'an interview is required first', noSeats: 'no seats are left in this program',
                conditionsPending: 'waiting for the mandatory conditions to be met', noReturnAvailable: 'nothing can be sent back from this status',
                interviewNotStarted: 'available once the interview has started', correctionExpired: 'the correction deadline has passed',
            },
            act: {
                assign: 'Assign an officer', reassign: 'Reassign', startVerification: 'Start verification', requestCorrections: 'Request corrections',
                verify: 'Mark as verified', assignReviewers: 'Assign reviewers', submitEvaluation: 'Submit my evaluation',
                completeAcademicReview: 'Complete the academic review', departmentRecommendation: 'Department recommendation',
                forwardToCommittee: 'Forward to the committee', scheduleInterview: 'Schedule an interview', decide: 'Record the decision',
                addCondition: 'Add a condition', promote: 'Offer a seat from the waitlist', changeWaitlistRank: 'Change waitlist position',
                enroll: 'Enroll', return: 'Send back', comment: 'Add a note', approveDocument: 'Approve', rejectDocument: 'Reject',
                waiveDocument: 'Waive', rescheduleInterview: 'Reschedule', cancelInterview: 'Cancel', recordAttendance: 'Record attendance',
                submitInterviewEvaluation: 'Evaluate', verifyCondition: 'Review evidence', waiveCondition: 'Waive',
            },
            f: {
                reason: 'Reason', comment: 'Comment (optional)', instructions: 'Instructions for the applicant',
                internalNote: 'Internal note (not shown to the applicant)', deadline: 'Deadline (optional)', docs: 'Documents to replace',
                fields: 'Form fields to correct (field names, separated by commas, optional)', staff: 'Staff member', reviewers: 'Reviewers',
                interviewers: 'Interviewers', override: 'Override the availability or workload limit (a reason is required)',
                recommendation: 'Recommendation', comments: 'Comments', startsAt: 'Date and time', duration: 'Length (minutes)', mode: 'Mode',
                location: 'Location', meetingUrl: 'Meeting link (https)', outcome: 'Decision', justification: 'Internal justification',
                applicantMessage: 'Message to the applicant (optional)', condTitle: 'Condition', condDescription: 'Details (optional)',
                condDeadline: 'Condition deadline', mandatory: 'Mandatory', kind: 'Kind', rank: 'New position', studentId: 'Student ID',
                notes: 'Notes (optional)', toStatus: 'Send back to', body: 'Text', noteKind: 'Type', approved: 'The evidence meets the condition',
                feedback: 'Feedback to the applicant (required when not accepted)', score: 'Score (0–10)', attended: 'The applicant attended',
                note: 'Internal note (optional)', rejectReason: 'Reason (shown to the applicant)', justificationPromote: 'Justification',
            },
            weight: (w, m) => `weight ${w}% · out of ${m}`,
            conditionalOnly: 'Filled in only for “Accept with conditions”.',
            opts: {
                outcome: { Accepted: 'Accept', ConditionallyAccepted: 'Accept with conditions', Waitlisted: 'Waitlist', Rejected: 'Reject' },
                recommendation: {
                    RecommendAcceptance: 'Recommend acceptance', RecommendConditionalAcceptance: 'Recommend conditional acceptance',
                    RecommendRejection: 'Recommend rejection', RecommendInterview: 'Interview first', RequestFurtherReview: 'Further academic review',
                },
                mode: { Online: 'Online', InPerson: 'In person' },
                noteKind: { InternalNote: 'Internal note', DepartmentComment: 'Department comment', CommitteeComment: 'Committee comment', ApplicantMessage: 'Message to the applicant' },
                condKind: { Admission: 'Before the admission becomes final', Enrollment: 'Before enrollment' },
            },
            docStatus: { Uploaded: 'Uploaded', Processing: 'Processing', PendingReview: 'Awaiting review', Approved: 'Approved', Rejected: 'Rejected', Waived: 'Waived', Expired: 'Replaced', Missing: 'Missing' },
            err: {
                staleVersion: 'Someone else changed this application. It has been reloaded: check it and try again.',
                requestInProgress: 'This action is already being processed.', forbidden: 'You do not have permission for this action.',
                conflictOfInterest: 'This person has a conflict of interest with the applicant.', invalidTransition: 'This change is not allowed from the current status.',
                invalidStatus: 'This action is not available at the current status.', noSeats: 'No seats are left in this program.',
                officerAtCapacity: 'This officer has reached the workload limit. Tick the override box and give a reason.',
                officerUnavailable: 'This officer is unavailable. Tick the override box and give a reason.',
                interviewerConflict: 'An interviewer already has an interview at that time.', usePromote: 'Use “Offer a seat from the waitlist”.',
                documentsNotApproved: 'Every required document must be approved (or waived) first.', alreadyEnrolled: 'Already enrolled.',
                studentIdTaken: 'This student ID is already in use.', required: 'This field is required.', invalid: 'This value is not valid.',
                range: 'This value is out of range.', past: 'Choose a time in the future.', httpsUrl: 'Use an https:// link.', notEligible: 'Not eligible for this application.',
            },
            sections: { comments: 'Notes and messages', evaluations: 'Evaluations', decision: 'Decision and offer', conditions: 'Conditions', interviews: 'Interviews', corrections: 'Correction requests' },
            noComments: 'No notes yet.',
            noDocs: 'No documents to show.',
            version: (v) => `version ${v}`,
            groups: { verification: 'Verification', academic: 'Academic review', interview: 'Interview', committee: 'Committee review' },
            deptRecs: 'Department recommendation',
            participants: 'Panel',
            average: (s) => `Average weighted score: ${s} / 100`,
            evalCount: (n, of) => `${n} of ${of} evaluations submitted`,
            hiddenEvals: (n) => `${n} more shown after you submit your own`,
            offer: (s, d) => `Offer: ${s} · answer by ${d}`,
            offerStatus: { Pending: 'awaiting the applicant', Accepted: 'accepted', Declined: 'declined', Expired: 'expired', Withdrawn: 'withdrawn' },
            condStatus: { Pending: 'Pending', Submitted: 'Evidence sent', UnderReview: 'Under review', Satisfied: 'Met', Rejected: 'Not accepted', Expired: 'Expired', Waived: 'Waived' },
            interviewStatus: { PendingScheduling: 'To schedule', Scheduled: 'Scheduled', Confirmed: 'Confirmed by the applicant', Rescheduled: 'Rescheduled', Completed: 'Completed', Cancelled: 'Cancelled', NoShow: 'No-show' },
            correctionStatus: { Open: 'Open', Responded: 'Answered', Closed: 'Closed', Cancelled: 'Cancelled', Expired: 'Expired' },
            due: (d) => `due ${d}`,
            noStaff: 'No eligible staff were found for this application.',
            confirmSimple: 'This is recorded in the application history.',
            move: (a, b) => `${a} → ${b}`,
            by: { System: 'system', Applicant: 'applicant' },
            events: {
                submitted: 'Application submitted', assigned: 'Officer assigned', reassigned: 'Officer reassigned', assignmentPending: 'Waiting for an officer',
                verificationStarted: 'Verification started', documentReviewed: 'Document reviewed', correctionsRequested: 'Corrections requested',
                correctionSaved: 'Correction saved', documentUploaded: 'Document uploaded', resubmitted: 'Resubmitted', correctionExpired: 'Correction deadline passed',
                verified: 'Verified', reviewersAssigned: 'Reviewers assigned', evaluationSubmitted: 'Evaluation submitted', departmentRecommendation: 'Department recommendation',
                forwardedToCommittee: 'Forwarded to the committee', interviewScheduled: 'Interview scheduled', interviewConfirmed: 'Interview confirmed',
                interviewRescheduled: 'Interview rescheduled', interviewCancelled: 'Interview cancelled', interviewEvaluated: 'Interview evaluated',
                decision: 'Decision recorded', offerAccepted: 'Offer accepted', offerDeclined: 'Offer declined', offerExpired: 'Offer expired',
                conditionAdded: 'Condition added', conditionEvidence: 'Condition evidence sent', conditionReviewed: 'Condition reviewed', conditionWaived: 'Condition waived',
                conditionsMet: 'Conditions met', conditionExpired: 'Condition expired', waitlistRank: 'Waitlist position changed', enrolled: 'Enrolled',
                withdrawn: 'Withdrawn', returned: 'Sent back', message: 'Message', workflowMigrated: 'Workflow version changed', stage: 'Stage changed', undo: 'Decision undone',
                academicReviewStarted: 'Academic review started', academicReviewCompleted: 'Academic review completed', furtherReviewRequested: 'Further academic review requested',
                interviewRequested: 'Interview requested', interviewRequired: 'Interview required', interviewUpdated: 'Interview details changed',
                interviewAttended: 'Attendance recorded', interviewNoShow: 'Applicant did not attend', interviewToReschedule: 'Interview to be rescheduled',
                interviewCompleted: 'Interview completed', interviewResultsForwarded: 'Interview results forwarded', promoted: 'Offered a seat from the waitlist',
            },
        },
        ar: {
            title: 'مسار الطلب',
            officer: 'موظف القبول',
            unassigned: 'لم يُسند بعد',
            seats: (t, c) => (c === null || c === undefined ? `${t} مقعدًا مشغولًا (بلا حد)` : `${t} من ${c} مقاعد مشغولة`),
            waitlist: (r, n) => `الترتيب ${r} من ${n} في قائمة الانتظار`,
            actions: 'الإجراءات المتاحة لك الآن',
            noActions: 'لا توجد إجراءات مطلوبة منك في هذه المرحلة.',
            reasons: {
                documentsNotApproved: 'بانتظار اعتماد جميع المستندات المطلوبة أو الإعفاء منها', evaluationsPending: 'بانتظار تقييمات المقيّمين',
                recommendationRequired: 'بانتظار توصية القسم', interviewRequired: 'يلزم إجراء مقابلة أولًا', noSeats: 'لا توجد مقاعد متبقية في هذا البرنامج',
                conditionsPending: 'بانتظار استيفاء الشروط الإلزامية', noReturnAvailable: 'لا يمكن إرجاع الطلب من هذه الحالة',
                interviewNotStarted: 'يتاح بعد بدء المقابلة', correctionExpired: 'انتهت مهلة التصحيح',
            },
            act: {
                assign: 'إسناد إلى موظف', reassign: 'إعادة الإسناد', startVerification: 'بدء التدقيق', requestCorrections: 'طلب تصحيحات',
                verify: 'اعتماد التدقيق', assignReviewers: 'تعيين المقيّمين', submitEvaluation: 'إرسال تقييمي', completeAcademicReview: 'إنهاء التقييم الأكاديمي',
                departmentRecommendation: 'توصية القسم', forwardToCommittee: 'إحالة إلى لجنة القبول', scheduleInterview: 'تحديد موعد مقابلة',
                decide: 'تسجيل القرار', addCondition: 'إضافة شرط', promote: 'منح مقعد من قائمة الانتظار', changeWaitlistRank: 'تغيير الترتيب في قائمة الانتظار',
                enroll: 'التسجيل', return: 'إرجاع الطلب', comment: 'إضافة ملاحظة', approveDocument: 'اعتماد', rejectDocument: 'رفض', waiveDocument: 'إعفاء',
                rescheduleInterview: 'تغيير الموعد', cancelInterview: 'إلغاء', recordAttendance: 'تسجيل الحضور', submitInterviewEvaluation: 'تقييم',
                verifyCondition: 'مراجعة الإثبات', waiveCondition: 'إعفاء',
            },
            f: {
                reason: 'السبب', comment: 'تعليق (اختياري)', instructions: 'التعليمات للمتقدم', internalNote: 'ملاحظة داخلية (لا تظهر للمتقدم)',
                deadline: 'المهلة (اختياري)', docs: 'المستندات المطلوب استبدالها', fields: 'حقول النموذج المطلوب تصحيحها (أسماء الحقول مفصولة بفواصل، اختياري)',
                staff: 'الموظف', reviewers: 'المقيّمون', interviewers: 'أعضاء لجنة المقابلة', override: 'تجاوز حد التوفر أو عبء العمل (يلزم ذكر السبب)',
                recommendation: 'التوصية', comments: 'الملاحظات', startsAt: 'التاريخ والوقت', duration: 'المدة (بالدقائق)', mode: 'طريقة المقابلة',
                location: 'المكان', meetingUrl: 'رابط الاجتماع (https)', outcome: 'القرار', justification: 'المبررات الداخلية',
                applicantMessage: 'رسالة إلى المتقدم (اختياري)', condTitle: 'الشرط', condDescription: 'التفاصيل (اختياري)', condDeadline: 'مهلة الشرط',
                mandatory: 'إلزامي', kind: 'النوع', rank: 'الترتيب الجديد', studentId: 'الرقم الجامعي', notes: 'ملاحظات (اختياري)', toStatus: 'الإرجاع إلى',
                body: 'النص', noteKind: 'النوع', approved: 'الإثبات يستوفي الشرط', feedback: 'ملاحظات للمتقدم (مطلوبة عند عدم القبول)', score: 'الدرجة (0–10)',
                attended: 'حضر المتقدم', note: 'ملاحظة داخلية (اختياري)', rejectReason: 'السبب (يظهر للمتقدم)', justificationPromote: 'المبررات',
            },
            weight: (w, m) => `الوزن ${w}% · من ${m}`,
            conditionalOnly: 'يُعبأ فقط عند اختيار «قبول بشروط».',
            opts: {
                outcome: { Accepted: 'قبول', ConditionallyAccepted: 'قبول بشروط', Waitlisted: 'قائمة الانتظار', Rejected: 'رفض' },
                recommendation: {
                    RecommendAcceptance: 'التوصية بالقبول', RecommendConditionalAcceptance: 'التوصية بالقبول المشروط', RecommendRejection: 'التوصية بالرفض',
                    RecommendInterview: 'مقابلة أولًا', RequestFurtherReview: 'مزيد من التقييم الأكاديمي',
                },
                mode: { Online: 'عن بُعد', InPerson: 'حضوري' },
                noteKind: { InternalNote: 'ملاحظة داخلية', DepartmentComment: 'ملاحظة القسم', CommitteeComment: 'ملاحظة اللجنة', ApplicantMessage: 'رسالة إلى المتقدم' },
                condKind: { Admission: 'قبل أن يصبح القبول نهائيًا', Enrollment: 'قبل التسجيل' },
            },
            docStatus: { Uploaded: 'مرفوع', Processing: 'قيد المعالجة', PendingReview: 'بانتظار المراجعة', Approved: 'معتمد', Rejected: 'مرفوض', Waived: 'معفى', Expired: 'مستبدل', Missing: 'غير موجود' },
            err: {
                staleVersion: 'غيّر شخص آخر هذا الطلب. أُعيد تحميله: راجعه ثم حاول مرة أخرى.', requestInProgress: 'هذا الإجراء قيد التنفيذ بالفعل.',
                forbidden: 'ليست لديك صلاحية لهذا الإجراء.', conflictOfInterest: 'لهذا الموظف تعارض مصالح مع المتقدم.',
                invalidTransition: 'هذا التغيير غير مسموح من الحالة الحالية.', invalidStatus: 'هذا الإجراء غير متاح في الحالة الحالية.',
                noSeats: 'لا توجد مقاعد متبقية في هذا البرنامج.', officerAtCapacity: 'بلغ هذا الموظف الحد الأقصى لعبء العمل. اختر التجاوز واذكر السبب.',
                officerUnavailable: 'هذا الموظف غير متاح. اختر التجاوز واذكر السبب.', interviewerConflict: 'لدى أحد أعضاء اللجنة مقابلة في الوقت نفسه.',
                usePromote: 'استخدم «منح مقعد من قائمة الانتظار».', documentsNotApproved: 'يجب اعتماد (أو إعفاء) جميع المستندات المطلوبة أولًا.',
                alreadyEnrolled: 'تم التسجيل مسبقًا.', studentIdTaken: 'هذا الرقم الجامعي مستخدم.', required: 'هذا الحقل مطلوب.', invalid: 'القيمة غير صحيحة.',
                range: 'القيمة خارج النطاق المسموح.', past: 'اختر وقتًا في المستقبل.', httpsUrl: 'استخدم رابطًا يبدأ بـ https://.', notEligible: 'غير مؤهل لهذا الطلب.',
            },
            sections: { comments: 'الملاحظات والرسائل', evaluations: 'التقييمات', decision: 'القرار والعرض', conditions: 'الشروط', interviews: 'المقابلات', corrections: 'طلبات التصحيح' },
            noComments: 'لا توجد ملاحظات بعد.',
            noDocs: 'لا توجد مستندات للعرض.',
            version: (v) => `الإصدار ${v}`,
            groups: { verification: 'التدقيق', academic: 'التقييم الأكاديمي', interview: 'المقابلة', committee: 'لجنة القبول' },
            deptRecs: 'توصية القسم',
            participants: 'اللجنة',
            average: (s) => `متوسط الدرجة الموزونة: ${s} / 100`,
            evalCount: (n, of) => `أُرسل ${n} من ${of} تقييمات`,
            hiddenEvals: (n) => `${n} تقييمات أخرى تظهر بعد إرسال تقييمك`,
            offer: (s, d) => `العرض: ${s} · الرد قبل ${d}`,
            offerStatus: { Pending: 'بانتظار رد المتقدم', Accepted: 'مقبول', Declined: 'مرفوض', Expired: 'منتهي', Withdrawn: 'مسحوب' },
            condStatus: { Pending: 'قيد الانتظار', Submitted: 'أُرسل الإثبات', UnderReview: 'قيد المراجعة', Satisfied: 'مستوفى', Rejected: 'غير مقبول', Expired: 'منتهي', Waived: 'معفى' },
            interviewStatus: { PendingScheduling: 'بانتظار التحديد', Scheduled: 'محددة', Confirmed: 'أكدها المتقدم', Rescheduled: 'أعيد تحديدها', Completed: 'مكتملة', Cancelled: 'ملغاة', NoShow: 'لم يحضر' },
            correctionStatus: { Open: 'مفتوح', Responded: 'تم الرد', Closed: 'مغلق', Cancelled: 'ملغى', Expired: 'منتهي' },
            due: (d) => `المهلة ${d}`,
            noStaff: 'لا يوجد موظفون مؤهلون لهذا الطلب.',
            confirmSimple: 'يُسجَّل هذا الإجراء في سجل الطلب.',
            move: (a, b) => `${a} ← ${b}`,
            by: { System: 'النظام', Applicant: 'المتقدم' },
            events: {
                submitted: 'تم تقديم الطلب', assigned: 'أُسند إلى موظف', reassigned: 'أعيد الإسناد', assignmentPending: 'بانتظار الإسناد',
                verificationStarted: 'بدأ التدقيق', documentReviewed: 'روجع مستند', correctionsRequested: 'طُلبت تصحيحات', correctionSaved: 'حُفظ تصحيح',
                documentUploaded: 'رُفع مستند', resubmitted: 'أعيد التقديم', correctionExpired: 'انتهت مهلة التصحيح', verified: 'اعتُمد التدقيق',
                reviewersAssigned: 'عُيّن المقيّمون', evaluationSubmitted: 'أُرسل تقييم', departmentRecommendation: 'توصية القسم', forwardedToCommittee: 'أحيل إلى اللجنة',
                interviewScheduled: 'حُدد موعد مقابلة', interviewConfirmed: 'أكد المتقدم المقابلة', interviewRescheduled: 'تغير موعد المقابلة',
                interviewCancelled: 'أُلغيت المقابلة', interviewEvaluated: 'قُيّمت المقابلة', decision: 'سُجل القرار', offerAccepted: 'قُبل العرض',
                offerDeclined: 'رُفض العرض', offerExpired: 'انتهت مهلة العرض', conditionAdded: 'أضيف شرط', conditionEvidence: 'أُرسل إثبات شرط',
                conditionReviewed: 'روجع شرط', conditionWaived: 'أعفي من شرط', conditionsMet: 'استوفيت الشروط', conditionExpired: 'انتهت مهلة شرط',
                waitlistRank: 'تغير الترتيب في قائمة الانتظار', enrolled: 'تم التسجيل', withdrawn: 'انسحب المتقدم', returned: 'أعيد الطلب',
                message: 'رسالة', workflowMigrated: 'تغير إصدار المسار', stage: 'تغيرت المرحلة', undo: 'أُلغي القرار',
                academicReviewStarted: 'بدأ التقييم الأكاديمي', academicReviewCompleted: 'اكتمل التقييم الأكاديمي', furtherReviewRequested: 'طُلب مزيد من التقييم الأكاديمي',
                interviewRequested: 'طُلبت مقابلة', interviewRequired: 'المقابلة مطلوبة', interviewUpdated: 'تغيرت تفاصيل المقابلة',
                interviewAttended: 'سُجل الحضور', interviewNoShow: 'لم يحضر المتقدم', interviewToReschedule: 'المقابلة بحاجة إلى موعد جديد',
                interviewCompleted: 'اكتملت المقابلة', interviewResultsForwarded: 'أحيلت نتائج المقابلة', promoted: 'مُنح مقعدًا من قائمة الانتظار',
            },
        },
    };
    const X = WF_STR[LANG];
    const DIR = IS_EN ? 'ltr' : 'rtl';
    const OTHER_PAGE = IS_EN ? 'admin.html' : 'admin-en.html';
    const PORTAL_PAGE = IS_EN ? 'en.html' : 'index.html';
    const LOCALE = IS_EN ? 'en-US' : 'ar-KW-u-nu-latn';
    const PAGE_SIZES = [10, 25, 50, 100];
    const WAITING_GROUPS = ['verification', 'academic', 'interview', 'committee'];   // workflow groups before the decision
    const NAV_KEY = 'aasu-ga-admin-nav';

    const fmtNum = (n, digits = 0) => new Intl.NumberFormat(LOCALE, { minimumFractionDigits: digits, maximumFractionDigits: digits }).format(n);
    const fmtWhen = (iso) => `${fmtStamp(iso)} · ${fmtTime(iso)}`;
    const norm = (s) => String(s || '').toLowerCase().replace(/[ً-ٰٟـ]/g, '').replace(/[أإآٱ]/g, 'ا').replace(/ى/g, 'ي').replace(/ة/g, 'ه');

    /* ---------- icons (24px stroke icons; the ones in FLIP mirror in RTL) ---------- */
    const ICONS = {
        cap: '<path d="M22 10 12 5 2 10l10 5 10-5z"/><path d="M6 12v5c3 3 9 3 12 0v-5"/>',
        dashboard: '<rect x="3" y="3" width="7" height="9" rx="1"/><rect x="14" y="3" width="7" height="5" rx="1"/><rect x="14" y="12" width="7" height="9" rx="1"/><rect x="3" y="16" width="7" height="5" rx="1"/>',
        inbox: '<polyline points="22 12 16 12 14 15 10 15 8 12 2 12"/><path d="M5.45 5.11 2 12v6a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2v-6l-3.45-6.89A2 2 0 0 0 16.76 4H7.24a2 2 0 0 0-1.79 1.11z"/>',
        files: '<path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><polyline points="14 2 14 8 20 8"/><line x1="8" y1="13" x2="16" y2="13"/><line x1="8" y1="17" x2="13" y2="17"/>',
        file: '<path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><polyline points="14 2 14 8 20 8"/>',
        users: '<path d="M17 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/><path d="M23 21v-2a4 4 0 0 0-3-3.87"/><path d="M16 3.13a4 4 0 0 1 0 7.75"/>',
        gear: '<circle cx="12" cy="12" r="3"/><path d="M19.4 15a1.65 1.65 0 0 0 .33 1.82l.06.06a2 2 0 1 1-2.83 2.83l-.06-.06a1.65 1.65 0 0 0-1.82-.33 1.65 1.65 0 0 0-1 1.51V21a2 2 0 1 1-4 0v-.09A1.65 1.65 0 0 0 9 19.4a1.65 1.65 0 0 0-1.82.33l-.06.06a2 2 0 1 1-2.83-2.83l.06-.06A1.65 1.65 0 0 0 4.68 15a1.65 1.65 0 0 0-1.51-1H3a2 2 0 1 1 0-4h.09A1.65 1.65 0 0 0 4.6 9a1.65 1.65 0 0 0-.33-1.82l-.06-.06a2 2 0 1 1 2.83-2.83l.06.06A1.65 1.65 0 0 0 9 4.68a1.65 1.65 0 0 0 1-1.51V3a2 2 0 1 1 4 0v.09a1.65 1.65 0 0 0 1 1.51 1.65 1.65 0 0 0 1.82-.33l.06-.06a2 2 0 1 1 2.83 2.83l-.06.06A1.65 1.65 0 0 0 19.4 9a1.65 1.65 0 0 0 1.51 1H21a2 2 0 1 1 0 4h-.09a1.65 1.65 0 0 0-1.51 1z"/>',
        link: '<path d="M18 13v6a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h6"/><polyline points="15 3 21 3 21 9"/><line x1="10" y1="14" x2="21" y2="3"/>',
        search: '<circle cx="11" cy="11" r="7"/><line x1="21" y1="21" x2="16.65" y2="16.65"/>',
        clear: '<circle cx="12" cy="12" r="10"/><line x1="15" y1="9" x2="9" y2="15"/><line x1="9" y1="9" x2="15" y2="15"/>',
        sheet: '<path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><polyline points="14 2 14 8 20 8"/><path d="m9.5 12.5 5 5m0-5-5 5"/>',
        bell: '<path d="M18 8A6 6 0 0 0 6 8c0 7-3 9-3 9h18s-3-2-3-9"/><path d="M13.73 21a2 2 0 0 1-3.46 0"/>',
        chevDown: '<polyline points="6 9 12 15 18 9"/>',
        chevUp: '<polyline points="18 15 12 9 6 15"/>',
        chevrons: '<polyline points="11 17 6 12 11 7"/><polyline points="18 17 13 12 18 7"/>',
        sort: '<line x1="4" y1="6" x2="13" y2="6"/><line x1="4" y1="12" x2="11" y2="12"/><line x1="4" y1="18" x2="9" y2="18"/><polyline points="15 15 18 18 21 15"/><line x1="18" y1="6" x2="18" y2="18"/>',
        grip: '<circle cx="9" cy="5" r="1"/><circle cx="15" cy="5" r="1"/><circle cx="9" cy="12" r="1"/><circle cx="15" cy="12" r="1"/><circle cx="9" cy="19" r="1"/><circle cx="15" cy="19" r="1"/>',
        drop: '<circle cx="12" cy="12" r="9"/><polyline points="12 8 16 12 12 16"/><line x1="8" y1="12" x2="16" y2="12"/>',
        forward: '<polyline points="13 17 18 12 13 7"/><polyline points="6 17 11 12 6 7"/>',
        down: '<line x1="12" y1="5" x2="12" y2="19"/><polyline points="19 12 12 19 5 12"/>',
        up: '<line x1="12" y1="19" x2="12" y2="5"/><polyline points="5 12 12 5 19 12"/>',
        reset: '<polyline points="1 4 1 10 7 10"/><path d="M3.51 15a9 9 0 1 0 2.13-9.36L1 10"/>',
        eye: '<path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z"/><circle cx="12" cy="12" r="3"/>',
        user: '<path d="M20 21v-2a4 4 0 0 0-4-4H8a4 4 0 0 0-4 4v2"/><circle cx="12" cy="7" r="4"/>',
        mail: '<rect x="2" y="4" width="20" height="16" rx="2"/><path d="m22 7-10 6L2 7"/>',
        flag: '<path d="M4 15s1-1 4-1 5 2 8 2 4-1 4-1V3s-1 1-4 1-5-2-8-2-4 1-4 1z"/><line x1="4" y1="22" x2="4" y2="15"/>',
        phone: '<path d="M22 16.92v3a2 2 0 0 1-2.18 2 19.79 19.79 0 0 1-8.63-3.07 19.5 19.5 0 0 1-6-6 19.79 19.79 0 0 1-3.07-8.67A2 2 0 0 1 4.11 2h3a2 2 0 0 1 2 1.72c.13.96.36 1.9.7 2.81a2 2 0 0 1-.45 2.11L8.09 9.91a16 16 0 0 0 6 6l1.27-1.27a2 2 0 0 1 2.11-.45c.91.34 1.85.57 2.81.7A2 2 0 0 1 22 16.92z"/>',
        gender: '<circle cx="10" cy="14" r="5"/><line x1="13.5" y1="10.5" x2="20" y2="4"/><polyline points="15 4 20 4 20 9"/>',
        idCard: '<rect x="2" y="5" width="20" height="14" rx="2"/><circle cx="8" cy="12" r="2"/><line x1="13" y1="10" x2="18" y2="10"/><line x1="13" y1="14" x2="17" y2="14"/>',
        calendar: '<rect x="3" y="4" width="18" height="18" rx="2"/><line x1="16" y1="2" x2="16" y2="6"/><line x1="8" y1="2" x2="8" y2="6"/><line x1="3" y1="10" x2="21" y2="10"/>',
        briefcase: '<rect x="2" y="7" width="20" height="14" rx="2"/><path d="M16 21V5a2 2 0 0 0-2-2h-4a2 2 0 0 0-2 2v16"/>',
        building: '<path d="M3 21h18"/><path d="M5 21V7l7-4 7 4v14"/><path d="M9 21v-6h6v6"/>',
        clock: '<circle cx="12" cy="12" r="10"/><polyline points="12 6 12 12 16 14"/>',
        award: '<circle cx="12" cy="8" r="6"/><polyline points="8.21 13.89 7 23 12 20 17 23 15.79 13.88"/>',
        globe: '<circle cx="12" cy="12" r="10"/><path d="M2 12h20M12 2a15.3 15.3 0 0 1 4 10 15.3 15.3 0 0 1-4 10 15.3 15.3 0 0 1-4-10 15.3 15.3 0 0 1 4-10z"/>',
        download: '<path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"/><polyline points="7 10 12 15 17 10"/><line x1="12" y1="15" x2="12" y2="3"/>',
        check: '<polyline points="20 6 9 17 4 12"/>',
        close: '<line x1="18" y1="6" x2="6" y2="18"/><line x1="6" y1="6" x2="18" y2="18"/>',
        moon: '<path d="M21 12.8A9 9 0 1 1 11.2 3a7 7 0 0 0 9.8 9.8z"/>',
        menu: '<line x1="4" y1="6" x2="20" y2="6"/><line x1="4" y1="12" x2="20" y2="12"/><line x1="4" y1="18" x2="20" y2="18"/>',
        logout: '<path d="M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4"/><polyline points="16 17 21 12 16 7"/><line x1="21" y1="12" x2="9" y2="12"/>',
        plus: '<line x1="12" y1="5" x2="12" y2="19"/><line x1="5" y1="12" x2="19" y2="12"/>',
        edit: '<path d="M12 20h9"/><path d="M16.5 3.5a2.12 2.12 0 0 1 3 3L7 19l-4 1 1-4Z"/>',
        info: '<circle cx="12" cy="12" r="10"/><line x1="12" y1="16" x2="12" y2="12"/><line x1="12" y1="8" x2="12.01" y2="8"/>',
        back: '<line x1="19" y1="12" x2="5" y2="12"/><polyline points="12 19 5 12 12 5"/>',
        next: '<polyline points="9 18 15 12 9 6"/>',
        prev: '<polyline points="15 18 9 12 15 6"/>',
        shield: '<path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z"/>',
        send: '<line x1="22" y1="2" x2="11" y2="13"/><polygon points="22 2 15 22 11 13 2 9 22 2"/>',
    };
    const FLIP = new Set(['chevrons', 'forward', 'logout', 'back', 'next', 'prev', 'drop']);
    const ic = (name, cls = '') =>
        `<svg class="ad-ic${FLIP.has(name) ? ' ad-flip' : ''}${cls ? ` ${cls}` : ''}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" focusable="false">${ICONS[name] || ''}</svg>`;

    // Sort cards: icon, icon color and the direction a card starts with.
    const SORT_KEYS = {
        gpa: { icon: 'cap', tone: 'violet', dir: 'desc' },
        lang: { icon: 'globe', tone: 'blue', dir: 'desc' },
        gradYear: { icon: 'award', tone: 'gold', dir: 'desc' },
        submitted: { icon: 'calendar', tone: 'green', dir: 'asc' },
        name: { icon: 'user', tone: 'teal', dir: 'asc' },
        civilId: { icon: 'idCard', tone: 'indigo', dir: 'asc' },
        email: { icon: 'mail', tone: 'pink', dir: 'asc' },
    };

    /* ---------- state ---------- */
    const blankFilters = () => ({ q: '', program: '', status: '', screening: '', studyMode: '', gender: '', nationality: '', gpaMin: '', gpaMax: '', from: '', to: '' });
    const readNav = () => { try { return localStorage.getItem(NAV_KEY) === 'collapsed'; } catch { return false; } };
    const state = {
        me: null,
        navCollapsed: readNav(),
        navOpen: false,                 // small screens: the sidebar slides in
        groups: { admissions: true, settings: true, links: true },
        menuQuery: '',
        popup: '',                      // 'notif' | 'user' | ''
        notif: { count: 0, items: [] },
        lookups: { nationalities: [] },
        filters: blankFilters(),        // what is typed in the search fields
        applied: blankFilters(),        // what the table shows (set by Search)
        sort: [],                       // active sort cards, highest priority first: { key }
        dirs: Object.fromEntries(Object.entries(SORT_KEYS).map(([k, v]) => [k, v.dir])),
        numberDir: 'desc',
        page: 1,
        pageSize: 10,
        list: null,
        listLoading: false,
        listError: false,
        detail: null,
        detailError: '',
        overview: null,
        staff: null,
        pageError: '',
    };

    const route = () => {
        const [path, qs] = location.hash.replace(/^#\/?/, '').split('?');
        const parts = path.split('/').filter(Boolean);
        const name = ['overview', 'applications', 'staff'].includes(parts[0]) ? parts[0] : 'applications';
        return { name, id: name === 'applications' && /^\d+$/.test(parts[1] || '') ? Number(parts[1]) : null, params: new URLSearchParams(qs || '') };
    };
    const titleOf = (r) => (r.name === 'applications' && r.id ? A.titles.detail : A.titles[r.name]);

    /* ---------- server ---------- */
    async function call(method, url, body) {
        try {
            return await api(method, url, body);
        } catch (err) {
            if (err.status === 401) signedOut();
            throw err;
        }
    }

    function queryString() {
        const p = new URLSearchParams();
        Object.entries(state.applied).forEach(([k, v]) => { if (String(v).trim()) p.set(k, String(v).trim()); });
        p.set('sort', [...state.sort.map((s) => `${s.key}:${state.dirs[s.key]}`), `number:${state.numberDir}`].join(','));
        p.set('page', String(state.page));
        p.set('pageSize', String(state.pageSize));
        return p.toString();
    }

    let listSeq = 0;
    async function loadList() {
        const seq = ++listSeq;
        state.listLoading = true;
        state.listError = false;
        renderResults();
        try {
            const list = await call('GET', `/api/admin/applications?${queryString()}`);
            if (seq !== listSeq) return;   // a newer request has been made
            state.list = list;
            state.page = list.page;
        } catch {
            if (seq !== listSeq) return;
            state.listError = true;
        }
        state.listLoading = false;
        renderResults();
    }

    async function loadDetail(id) {
        state.detail = null;
        state.detailError = '';
        try {
            const d = await call('GET', `/api/admin/applications/${id}`);
            if (route().id !== id) return;
            state.detail = d;
        } catch (err) {
            if (err.status === 401) return;
            state.detailError = err.status === 404 ? A.notFound : A.err.network;
        }
        renderMain();
    }

    async function loadPage(name, url) {
        state.pageError = '';
        try {
            state[name] = await call('GET', url);
        } catch (err) {
            if (err.status === 401) return;
            state.pageError = err.status === 403 ? A.forbidden : A.err.network;
        }
        if (route().name === (name === 'overview' ? 'overview' : 'staff')) renderMain();
    }

    async function loadNotif() {
        if (!state.me) return;
        try {
            const n = await call('GET', '/api/admin/notifications');
            const changed = n.count !== state.notif.count || JSON.stringify(n.items) !== JSON.stringify(state.notif.items);
            state.notif = n;
            if (changed) { renderTop(); renderNavList(); }
        } catch { /* try again on the next tick */ }
    }

    async function loadLookups() {
        try {
            state.lookups = await call('GET', '/api/admin/lookups');
            const sel = root.querySelector('#ad-f-nationality');
            if (sel) sel.outerHTML = selectHtml('nationality', state.lookups.nationalities.map((n) => [n, n]));
        } catch { /* the nationality list stays empty */ }
    }

    /* ---------- live region and dialogs ---------- */
    const live = document.createElement('p');
    live.className = 'ad-sr';
    live.setAttribute('aria-live', 'polite');
    document.body.append(live);
    const announce = (m) => { live.textContent = ''; setTimeout(() => { live.textContent = m; }, 60); };

    /* ---------- shell: sidebar + top bar ---------- */
    function menuGroups() {
        const r = route();
        const groups = [{
            key: 'admissions', label: A.groups.admissions, icon: 'cap',
            items: [
                { label: A.nav.overview, icon: 'dashboard', href: '#/overview', active: r.name === 'overview' },
                { label: A.nav.applications, icon: 'files', href: '#/applications', active: r.name === 'applications' && (r.id || state.applied.status !== 'new') },
                { label: A.nav.newApps, icon: 'inbox', href: '#/applications?status=new', active: r.name === 'applications' && !r.id && state.applied.status === 'new', badge: state.notif.count },
            ],
        }];
        if (can('admin.users')) {
            groups.push({ key: 'settings', label: A.groups.settings, icon: 'gear', items: [{ label: A.nav.staff, icon: 'users', href: '#/staff', active: r.name === 'staff' }] });
        }
        groups.push({ key: 'links', label: A.groups.links, icon: 'link', items: [{ label: A.nav.portal, icon: 'link', href: PORTAL_PAGE, external: true }] });
        return groups;
    }

    function viewNavList() {
        const q = norm(state.menuQuery.trim());
        const html = menuGroups().map((g) => {
            const items = g.items.filter((i) => !q || norm(i.label).includes(q) || norm(g.label).includes(q));
            if (!items.length) return '';
            const open = Boolean(q) || state.groups[g.key];
            return `
                <li class="ad-group${open ? ' is-open' : ''}">
                    <button type="button" class="ad-group-btn" data-act="group" data-group="${g.key}" aria-expanded="${open}" aria-controls="ad-g-${g.key}" title="${esc(g.label)}">
                        ${ic(g.icon)}<span class="ad-label">${esc(g.label)}</span>${ic('chevDown', 'ad-chev')}
                    </button>
                    <ul class="ad-sub" id="ad-g-${g.key}">
                        ${items.map((i) => `
                        <li><a class="ad-sub-link${i.active ? ' is-active' : ''}" href="${esc(i.href)}"${i.active ? ' aria-current="page"' : ''}${i.external ? ' target="_blank" rel="noopener"' : ''} title="${esc(i.label)}">
                            ${ic(i.icon)}<span class="ad-label">${esc(i.label)}</span>${i.badge ? `<span class="ad-count">${i.badge > 99 ? '99+' : fmtNum(i.badge)}</span>` : ''}
                        </a></li>`).join('')}
                    </ul>
                </li>`;
        }).join('');
        return html || `<li class="ad-menu-none">${esc(A.menuNone)}</li>`;
    }

    function viewSide() {
        return `
            <div class="ad-brand">
                <a class="ad-logo" href="#/applications"><img src="assets/logo-${LANG}-white.png" alt="${esc(A.org)}" width="168" height="80"></a>
            </div>
            <div class="ad-menu-search">
                <label class="ad-sr" for="ad-menu-q">${esc(A.menuSearch)}</label>
                ${ic('search')}
                <input class="ad-menu-input" id="ad-menu-q" type="search" placeholder="${esc(A.menuSearchPh)}" value="${esc(state.menuQuery)}" data-act="menu-search" autocomplete="off">
            </div>
            <nav class="ad-nav" aria-label="${esc(A.menu)}"><ul class="ad-groups" id="ad-nav-list">${viewNavList()}</ul></nav>`;
    }

    function viewTop() {
        const r = route();
        const n = state.notif.count;
        const me = state.me;
        const initials = (me.displayName || me.userName).trim().split(/\s+/).slice(0, 2).map((w) => w[0]).join('');
        const dark = document.documentElement.dataset.theme === 'dark';
        const notifItems = state.notif.items.map((x) => {
            const p = programById(x.program);
            return `
                <li><a class="ad-notif-item" href="#/applications/${x.id}">
                    <span class="ad-req ad-req--sm"><span aria-hidden="true">#</span>${fmtNum(x.number)}</span>
                    <span class="ad-notif-text"><bdi class="ad-notif-name">${esc(x.name)}</bdi><span class="ad-notif-meta">${esc(p ? p.name[LANG] : '')} · ${esc(fmtStamp(x.submittedAt))}</span></span>
                </a></li>`;
        }).join('');
        return `
            <button type="button" class="ad-top-btn ad-collapse" data-act="collapse" aria-pressed="${state.navCollapsed}" title="${esc(state.navCollapsed ? A.expand : A.collapse)}">${ic('chevrons')}<span class="ad-sr">${esc(A.collapse)}</span></button>
            <button type="button" class="ad-top-btn ad-burger" data-act="open-nav" aria-expanded="${state.navOpen}" aria-controls="ad-side">${ic('menu')}<span class="ad-sr">${esc(A.openMenu)}</span></button>
            <a class="ad-lang" href="${OTHER_PAGE}${esc(location.hash)}" hreflang="${IS_EN ? 'ar' : 'en'}" lang="${IS_EN ? 'ar' : 'en'}"><span>${esc(A.lang)}</span>${ic('globe')}</a>
            <button type="button" class="ad-top-btn ad-theme" data-act="theme" aria-pressed="${dark}" title="${esc(A.theme)}">${ic('moon')}<span class="ad-sr">${esc(A.theme)}</span></button>
            <h1 class="ad-title" id="ad-title">${esc(titleOf(r))}</h1>
            <div class="ad-pop-wrap">
                <button type="button" class="ad-notif-btn" data-act="notif" aria-expanded="${state.popup === 'notif'}" aria-controls="ad-notif-pop" aria-label="${esc(`${A.notifications}: ${A.notifCount(n)}`)}">
                    ${ic('chevDown', 'ad-caret')}${ic('bell')}${n ? `<span class="ad-bubble" aria-hidden="true">${n > 99 ? '99+' : fmtNum(n)}</span>` : ''}
                </button>
                <div class="ad-pop ad-pop--notif" id="ad-notif-pop"${state.popup === 'notif' ? '' : ' hidden'}>
                    <p class="ad-pop-title">${esc(A.notifTitle)} <span class="ad-pop-count">${esc(A.notifCount(n))}</span></p>
                    ${notifItems ? `<ul class="ad-notif-list">${notifItems}</ul>` : `<p class="ad-pop-empty">${esc(A.notifEmpty)}</p>`}
                    ${n ? `<a class="ad-pop-foot" href="#/applications?status=new">${esc(A.notifAll)}</a>` : ''}
                </div>
            </div>
            <div class="ad-pop-wrap">
                <button type="button" class="ad-user-btn" data-act="user" aria-expanded="${state.popup === 'user'}" aria-controls="ad-user-pop">
                    <span class="ad-user-text"><span class="ad-hello">${esc(A.hello)}</span><bdi class="ad-user-name">${esc(me.displayName)}</bdi></span>
                    <span class="ad-avatar" aria-hidden="true">${esc(initials)}</span>
                </button>
                <div class="ad-pop ad-pop--user" id="ad-user-pop"${state.popup === 'user' ? '' : ' hidden'}>
                    <p class="ad-pop-title"><bdi>${esc(me.displayName)}</bdi><span class="ad-pop-count"><bdi dir="ltr">${esc(me.userName)}</bdi> · ${esc(rolesText(me))}</span></p>
                    <button type="button" class="ad-pop-action" data-act="signout">${ic('logout')}<span>${esc(A.signOut)}</span></button>
                </div>
            </div>`;
    }

    function renderShell() {
        root.innerHTML = `
            <div class="ad-app${state.navCollapsed ? ' is-collapsed' : ''}${state.navOpen ? ' is-open' : ''}" id="ad-app">
                <aside class="ad-side" id="ad-side">${viewSide()}</aside>
                <div class="ad-scrim" data-act="close-nav" aria-hidden="true"></div>
                <div class="ad-frame">
                    <header class="ad-top" id="ad-top">${viewTop()}</header>
                    <main class="ad-main" id="ad-main" tabindex="-1"></main>
                </div>
            </div>`;
    }

    // Re-renders a region and puts focus back on the control that had it.
    function keepFocus(el, html) {
        if (!el) return;
        const had = el.contains(document.activeElement) ? document.activeElement.dataset?.act : null;
        el.innerHTML = html;
        if (had) el.querySelector(`[data-act="${had}"]`)?.focus();
    }
    const renderTop = () => keepFocus(root.querySelector('#ad-top'), state.me ? viewTop() : '');
    const renderNavList = () => keepFocus(root.querySelector('#ad-nav-list'), viewNavList());

    function setNavOpen(open) {
        state.navOpen = open;
        root.querySelector('#ad-app')?.classList.toggle('is-open', open);
        root.querySelector('[data-act="open-nav"]')?.setAttribute('aria-expanded', String(open));
        if (open) root.querySelector('#ad-menu-q')?.focus();
    }

    /* ---------- page: applications ---------- */
    const fieldId = (k) => `ad-f-${k}`;
    function selectHtml(k, options) {
        return `
            <select class="ad-input" id="${fieldId(k)}" name="${k}" data-filter="${k}">
                <option value="">${esc(A.any)}</option>
                ${options.map(([v, l]) => `<option value="${esc(v)}"${state.filters[k] === v ? ' selected' : ''}>${esc(l)}</option>`).join('')}
            </select>`;
    }
    const fSelect = (k, options) => `<div class="ad-field"><label class="ad-label-sm" for="${fieldId(k)}">${esc(A.f[k])}</label>${selectHtml(k, options)}</div>`;
    const fInput = (k, type, attrs = '', wide = false) => `
        <div class="ad-field${wide ? ' ad-field--wide' : ''}">
            <label class="ad-label-sm" for="${fieldId(k)}">${esc(A.f[k])}</label>
            <input class="ad-input" id="${fieldId(k)}" name="${k}" type="${type}" value="${esc(state.filters[k])}" data-filter="${k}" ${attrs}>
        </div>`;

    function viewApplications() {
        return `
            <section class="ad-card ad-filters" aria-labelledby="ad-filters-title">
                <h2 class="ad-sr" id="ad-filters-title">${esc(A.filtersTitle)}</h2>
                <form class="ad-filter-form" data-form="filters" role="search" novalidate>
                    <div class="ad-filter-grid">
                        ${fInput('q', 'search', `placeholder="${esc(A.f.qPh)}" autocomplete="off"`, true)}
                        ${fSelect('program', PROGRAMS.map((p) => [p.id, p.name[LANG]]))}
                        ${fSelect('status', Object.entries(A.statuses))}
                        ${fSelect('screening', Object.entries(A.screenings))}
                        ${fSelect('studyMode', Object.entries(T.opts.studyMode))}
                        ${fSelect('gender', Object.entries(T.opts.gender))}
                        ${fSelect('nationality', state.lookups.nationalities.map((n) => [n, n]))}
                        ${fInput('gpaMin', 'number', 'min="0" max="4" step="0.01" inputmode="decimal" dir="ltr"')}
                        ${fInput('gpaMax', 'number', 'min="0" max="4" step="0.01" inputmode="decimal" dir="ltr"')}
                        ${fInput('from', 'date')}
                        ${fInput('to', 'date')}
                    </div>
                    <div class="ad-filter-actions">
                        <button type="submit" class="ad-btn ad-btn--search">${ic('search')}<span>${esc(A.search)}</span></button>
                        <button type="button" class="ad-btn ad-btn--clear" data-act="clear">${ic('clear')}<span>${esc(A.clear)}</span></button>
                        <button type="button" class="ad-btn ad-btn--export" data-act="export">${ic('sheet')}<span>${esc(A.export)}</span></button>
                    </div>
                </form>
            </section>
            <section class="ad-card ad-sort" id="ad-sort" aria-label="${esc(A.sortTitle)}">${viewSort()}</section>
            <section class="ad-results" id="ad-results">${viewResults()}</section>`;
    }

    function chip(key, active, index) {
        const k = SORT_KEYS[key];
        const label = A.sortKeys[key];
        const dir = state.dirs[key];
        return `
            <li class="ad-chip${active ? ' is-active' : ''}" draggable="true" data-key="${key}" data-zone="${active ? 'active' : 'available'}">
                ${active ? `<span class="ad-chip-n" aria-hidden="true">${fmtNum(index + 1)}</span>` : ''}
                <button type="button" class="ad-chip-main" data-act="${active ? 'sort-chip' : 'sort-add'}" data-key="${key}"
                    aria-label="${esc(active ? `${index + 1}. ${label}, ${A[dir]}` : A.sortAdd(label))}" aria-describedby="ad-sort-help">
                    <span class="ad-chip-ic ad-tone-${k.tone}">${ic(k.icon)}</span><span class="ad-chip-label">${esc(label)}</span>
                </button>
                <button type="button" class="ad-chip-dir" data-act="sort-dir" data-key="${key}" aria-label="${esc(A.sortDir(label, A[dir]))}" title="${esc(A[dir])}">${ic(dir === 'desc' ? 'down' : 'up')}</button>
                ${active ? `<button type="button" class="ad-chip-x" data-act="sort-remove" data-key="${key}" aria-label="${esc(A.sortRemove(label))}">${ic('close')}</button>` : ''}
            </li>`;
    }

    function viewSort() {
        const activeKeys = state.sort.map((s) => s.key);
        const available = Object.keys(SORT_KEYS).filter((k) => !activeKeys.includes(k));
        return `
            <div class="ad-sort-col">
                <h2 class="ad-sort-h">${ic('grip')}<span>${esc(A.sortAvailable)}</span></h2>
                <ul class="ad-zone ad-zone--available" data-zone="available" aria-label="${esc(A.sortAvailable)}">
                    ${available.map((k) => chip(k, false)).join('')}
                </ul>
            </div>
            <span class="ad-sort-arrow" aria-hidden="true">${ic('forward')}</span>
            <div class="ad-sort-col ad-sort-col--active">
                <h2 class="ad-sort-h">${ic('sort')}<span>${esc(A.sortActive)}</span><span class="ad-sort-hint">${esc(A.sortHint)}</span></h2>
                <ol class="ad-zone ad-zone--active${activeKeys.length ? '' : ' is-empty'}" data-zone="active" aria-label="${esc(A.sortActive)}">
                    ${activeKeys.length ? state.sort.map((s, i) => chip(s.key, true, i)).join('') : `<li class="ad-zone-empty">${ic('drop')}<span>${esc(A.sortDrop)}</span></li>`}
                </ol>
                <p class="ad-sr" id="ad-sort-help">${esc(A.sortHelp)}</p>
            </div>
            <button type="button" class="ad-btn ad-btn--reset" data-act="sort-reset"${activeKeys.length ? '' : ' disabled'}>${ic('reset')}<span>${esc(A.sortReset)}</span></button>`;
    }

    // The workflow status (the earlier stage and decision are still sent for older clients).
    const statusPill = (it) => statusPillOf(it.status);
    const screenPill = (it) => `<span class="ad-pill ad-pill--${it.meetsMinimum ? 'meets' : 'below'}">${esc(it.meetsMinimum ? A.meets : A.below)}</span>`;

    function row(it) {
        const p = programById(it.program);
        const test = TESTS[it.langTest];
        const fact = (icon, label, raw, html, extra = '') => (raw === null || raw === undefined || raw === ''
            ? '' : `<li>${ic(icon)}<span class="ad-k">${esc(label)}:</span><span class="ad-v">${html ?? esc(raw)}</span>${extra}</li>`);
        return `
            <tr>
                <td class="ad-c-num">
                    <span class="ad-req"><span aria-hidden="true">#</span>${fmtNum(it.number)}</span>
                    <span class="ad-date">${ic('calendar')}${esc(fmtStamp(it.submittedAt))}</span>
                    <span class="ad-ref"><bdi dir="ltr">${esc(it.ref)}</bdi></span>
                </td>
                <td class="ad-c-status">
                    <span class="ad-k">${esc(A.k.status)}:</span>${statusPill(it)}
                    <span class="ad-k">${esc(A.k.screening)}:</span>${screenPill(it)}
                </td>
                <td class="ad-c-facts"><ul class="ad-facts">
                    ${fact('user', A.k.name, it.name, `<bdi>${esc(it.name)}</bdi>`)}
                    ${fact('mail', A.k.email, it.email, `<bdi dir="ltr">${esc(it.email)}</bdi>`)}
                    ${fact('flag', A.k.nationality, it.nationality, `<bdi>${esc(it.nationality)}</bdi>`)}
                    ${fact('phone', A.k.mobile, it.mobile, `<bdi dir="ltr">${esc(it.mobile)}</bdi>`)}
                    ${fact('gender', A.k.gender, optLabel('gender', it.gender))}
                    ${fact('idCard', A.k.civilId, it.civilId, `<bdi dir="ltr">${esc(it.civilId)}</bdi>`)}
                </ul></td>
                <td class="ad-c-facts"><ul class="ad-facts">
                    ${fact('briefcase', A.k.program, p ? p.name[LANG] : '')}
                    ${fact('building', A.k.college, p ? COLLEGES[p.college][LANG] : '')}
                    ${fact('clock', A.k.studyMode, optLabel('studyMode', it.studyMode))}
                    ${fact('award', A.k.gpa, it.gpa, `${fmtNum(it.gpa ?? 0, 2)} / 4.0`, it.gpa !== null && it.gpa < REQ.minGpa ? `<span class="ad-warn">${esc(A.belowMin)}</span>` : '')}
                    ${fact('globe', A.k.lang, test ? it.langScore : null, test ? `${esc(test.label)} · ${fmtNum(it.langScore ?? 0, it.langTest === 'ielts' ? 1 : 0)}` : '')}
                    ${fact('cap', A.k.gradYear, it.gradYear, String(it.gradYear))}
                </ul></td>
                <td class="ad-c-act"><a class="ad-eye" href="#/applications/${it.id}" aria-label="${esc(A.view(it.name))}" title="${esc(A.viewShort)}">${ic('eye')}</a></td>
            </tr>`;
    }

    function pageList(page, pages) {
        const set = new Set([1, pages, page - 1, page, page + 1].filter((n) => n >= 1 && n <= pages));
        const sorted = [...set].sort((a, b) => a - b);
        const out = [];
        sorted.forEach((n, i) => { if (i && n - sorted[i - 1] > 1) out.push('…'); out.push(n); });
        return out;
    }

    function viewResults() {
        const L = state.list;
        const sizes = `
            <label class="ad-len">${esc(A.show)}
                <select class="ad-input ad-len-select" data-act="page-size">${PAGE_SIZES.map((n) => `<option value="${n}"${n === state.pageSize ? ' selected' : ''}>${fmtNum(n)}</option>`).join('')}</select>
                ${esc(A.entries)}
            </label>`;
        if (state.listError && !L) {
            return `${sizes}<div class="ad-card ad-empty" role="alert"><p>${esc(A.loadFailed)}</p><button type="button" class="ad-btn ad-btn--primary" data-act="reload">${esc(A.retry)}</button></div>`;
        }
        if (!L) return `${sizes}<p class="ad-muted">${esc(A.loading)}</p>`;
        const first = L.total ? (L.page - 1) * L.pageSize + 1 : 0;
        const last = Math.min(L.total, L.page * L.pageSize);
        const numberFirst = !state.sort.length;
        const pages = Math.max(1, Math.ceil(L.total / L.pageSize));
        return `
            <div class="ad-results-bar">
                ${sizes}
                <p class="ad-info" role="status">${esc(A.showing(fmtNum(first), fmtNum(last), fmtNum(L.total)))}${state.listError ? ` · <span class="ad-error-text">${esc(A.loadFailed)}</span>` : ''}</p>
            </div>
            <div class="ad-table-wrap${state.listLoading ? ' is-loading' : ''}" tabindex="0" role="region" aria-labelledby="ad-title" aria-busy="${state.listLoading}">
                <table class="ad-table">
                    <caption class="ad-sr">${esc(A.titles.applications)} — ${esc(A.showing(first, last, L.total))}</caption>
                    <thead><tr>
                        <th scope="col" class="ad-th-num"${numberFirst ? ` aria-sort="${state.numberDir === 'asc' ? 'ascending' : 'descending'}"` : ''}>
                            <button type="button" class="ad-th-sort" data-act="number-sort" aria-label="${esc(A.numberSort(A[state.numberDir]))}">${ic(state.numberDir === 'asc' ? 'chevUp' : 'chevDown')}<span>${esc(A.cols.number)}</span></button>
                        </th>
                        <th scope="col">${esc(A.cols.status)}</th>
                        <th scope="col">${esc(A.cols.applicant)}</th>
                        <th scope="col">${esc(A.cols.academic)}</th>
                        <th scope="col" class="ad-th-act">${esc(A.cols.actions)}</th>
                    </tr></thead>
                    <tbody>${L.items.map(row).join('') || `<tr><td colspan="5" class="ad-none">${esc(A.none)}</td></tr>`}</tbody>
                </table>
            </div>
            ${pages > 1 ? `
            <nav class="ad-pager" aria-label="${esc(A.pages)}">
                <button type="button" class="ad-page" data-act="page" data-page="${L.page - 1}"${L.page <= 1 ? ' disabled' : ''}>${ic('prev')}<span>${esc(A.prev)}</span></button>
                ${pageList(L.page, pages).map((n) => (n === '…' ? '<span class="ad-page-gap" aria-hidden="true">…</span>'
                    : `<button type="button" class="ad-page${n === L.page ? ' is-current' : ''}" data-act="page" data-page="${n}"${n === L.page ? ' aria-current="page"' : ''}>${fmtNum(n)}</button>`)).join('')}
                <button type="button" class="ad-page" data-act="page" data-page="${L.page + 1}"${L.page >= pages ? ' disabled' : ''}><span>${esc(A.next)}</span>${ic('next')}</button>
            </nav>` : ''}`;
    }

    const renderResults = () => keepFocus(root.querySelector('#ad-results'), viewResults());
    const renderSort = (focusKey) => {
        const box = root.querySelector('#ad-sort');
        if (!box) return;
        box.innerHTML = viewSort();
        if (focusKey) box.querySelector(`.ad-chip[data-key="${focusKey}"] .ad-chip-main`)?.focus();
    };

    function sortChanged(focusKey, message = A.sortUpdated) {
        state.page = 1;
        renderSort(focusKey);
        announce(message);
        loadList();
    }
    function addSort(key, index = state.sort.length) {
        const rest = state.sort.filter((s) => s.key !== key);
        rest.splice(Math.max(0, Math.min(index, rest.length)), 0, { key });
        state.sort = rest;
        const n = state.sort.findIndex((s) => s.key === key) + 1;
        sortChanged(key, A.sortMoved(A.sortKeys[key], n));
    }
    function removeSort(key) {
        state.sort = state.sort.filter((s) => s.key !== key);
        sortChanged(key);
    }

    /* ---------- page: one application ---------- */
    // The English test as HTML: the Latin test name and score stay together, the (localized) date follows.
    function testLine(d) {
        const t = TESTS[d.langTest];
        if (!t) return '';
        const v = (k) => esc(String(d[k] ?? '').trim() || '—');
        const bands = d.langTest === 'ielts'
            ? ` (${['Reading', 'Listening', 'Speaking', 'Writing'].map((b) => `${esc(T.bands[b.toLowerCase()])} ${v(`ielts${b}`)}`).join(' · ')})` : '';
        return `<bdi dir="ltr">${esc(t.label)} — ${v('langScore')}</bdi>${bands}${d.langDate ? ` · ${esc(fmtDay(d.langDate))}` : ''}`;
    }

    function viewDetail() {
        const back = `<a class="ad-back" href="#/applications">${ic('back')}<span>${esc(A.back)}</span></a>`;
        if (state.detailError) return `${back}<div class="ad-card ad-empty" role="alert"><p>${esc(state.detailError)}</p></div>`;
        const D = state.detail;
        if (!D) return `${back}<p class="ad-muted">${esc(A.loading)}</p>`;
        const it = D.item;
        const d = D.data;
        const p = programById(it.program);
        const test = TESTS[d.langTest];
        const flag = (ok) => `<span class="ad-flag ${ok ? 'is-ok' : 'is-low'}">${ic(ok ? 'check' : 'info')}${esc(ok ? A.meets : A.below)}</span>`;
        const rows = (pairs) => `<dl class="ad-dl">${pairs.filter(Boolean).map(([k, v]) => `<div><dt>${esc(k)}</dt><dd>${v || '—'}</dd></div>`).join('')}</dl>`;
        const titles = docTitles();

        const docs = D.documents.map((x) => `
            <li class="ad-doc">
                <span class="ad-doc-ic" aria-hidden="true">${ic('file')}</span>
                <div class="ad-doc-body">
                    <p class="ad-doc-title">${esc(titles[x.key] || x.key)} ${pill(DOC_TONE[x.status] || 'neutral', X.docStatus[x.status] || x.status)}${x.version > 1 ? ` <span class="ad-sub-text">${esc(X.version(fmtNum(x.version)))}</span>` : ''}</p>
                    <p class="ad-doc-meta"><bdi>${esc(x.name)}</bdi> · ${esc(fmtSize(x.size))} · ${esc(fmtStamp(x.at))}${x.source === 'signup' ? ` · ${esc(A.fromSignup)}` : ''}${x.autofill ? ` · ${esc(A.autofill[x.autofill] || '')}` : ''}</p>
                    ${x.reviewReason ? `<p class="ad-doc-meta">${ic('info')} ${esc(x.reviewReason)}</p>` : ''}
                </div>
                <div class="ad-doc-actions">
                    <a class="ad-btn ad-btn--ghost ad-btn--sm" href="/api/admin/documents/${x.id}" target="_blank" rel="noopener">${ic('eye')}<span>${esc(A.openDoc)}</span></a>
                    <a class="ad-btn ad-btn--ghost ad-btn--sm" href="/api/admin/documents/${x.id}?download=true" download>${ic('download')}<span>${esc(A.downloadDoc)}</span></a>
                    ${targetButtons(x.id, ['approveDocument', 'rejectDocument', 'waiveDocument'])}
                </div>
            </li>`).join('');

        return `
            ${back}
            <section class="ad-card ad-head" aria-labelledby="ad-name">
                <div class="ad-head-main">
                    <p class="ad-head-meta"><span class="ad-req"><span aria-hidden="true">#</span>${fmtNum(it.number)}</span><bdi dir="ltr">${esc(it.ref)}</bdi><span>${esc(A.submittedOn(fmtWhen(it.submittedAt)))}</span></p>
                    <h2 class="ad-name" id="ad-name" tabindex="-1"><bdi>${esc(it.name)}</bdi></h2>
                    <p class="ad-head-program">${esc(p ? `${p.name[LANG]} — ${COLLEGES[p.college][LANG]}` : '—')} · ${esc(optLabel('studyMode', d.studyMode))} · ${esc(optLabel('gradStatus', d.gradStatus))}</p>
                </div>
                <dl class="ad-head-status">
                    <div><dt>${esc(A.k.status)}</dt><dd>${statusPill(it)}</dd></div>
                    <div><dt>${esc(A.k.screening)}</dt><dd>${screenPill(it)}</dd></div>
                </dl>
            </section>
            <div class="ad-detail">
                <div class="ad-detail-main">
                    <section class="ad-card ad-sec">
                        <h3 class="ad-sec-title">${ic('user')}<span>${esc(A.sections.personal)}</span></h3>
                        ${rows([
                            it.civilId ? [T.civilId, `<bdi dir="ltr">${esc(it.civilId)}</bdi>`] : null, [A.email, `<bdi dir="ltr">${esc(it.email)}</bdi>`],
                            [T.birthday, esc(fmtDay(d.birthday))], [T.nationality, `<bdi>${esc(d.nationality)}</bdi>`],
                            [T.mobile, `<bdi dir="ltr">${esc(d.mobile)}</bdi>`], [T.gender, esc(optLabel('gender', d.gender))],
                            [T.passportNo, `<bdi dir="ltr">${esc(d.passportNo)}</bdi>`], [T.passportExpiry, esc(fmtDay(d.passportExpiry))],
                            [T.address, d.address ? `<bdi>${esc(d.address)}</bdi>` : ''],
                        ])}
                    </section>
                    <section class="ad-card ad-sec">
                        <h3 class="ad-sec-title">${ic('cap')}<span>${esc(A.sections.academic)}</span></h3>
                        ${rows([
                            [T.gpa, d.gpa ? `${esc(d.gpa)} / 4.0 ${flag(Number(d.gpa) >= REQ.minGpa)}` : ''],
                            [T.langSection, test ? `${testLine(d)} ${flag(Number(d.langScore) >= test.min)}` : ''],
                            [T.university, `<bdi>${esc(d.university)}</bdi>`], [T.major, `<bdi>${esc(d.major)}</bdi>`],
                            d.gradStatus === 'expected' ? [T.gradDateExpected, esc(fmtDay(d.gradDate))] : [T.gradYear, esc(d.gradYear)],
                            [T.degreeType, esc(optLabel('degree', d.degree))], [T.institution, esc(optLabel('institution', d.institution))],
                            [T.greSection, esc(greSummary(d) || T.notProvided)], [T.otherSection, `<bdi>${esc(otherSummary(d) || T.notProvided)}</bdi>`],
                            [A.declarations, D.declarations.every(Boolean) ? `${ic('check', 'ad-ok-ic')} ${esc(A.declAll)}` : ''],
                        ])}
                    </section>
                    <section class="ad-card ad-sec">
                        <h3 class="ad-sec-title">${ic('files')}<span>${esc(A.sections.docs)}</span></h3>
                        ${docs ? `<ul class="ad-docs">${docs}</ul>` : `<p class="ad-muted">${esc(X.noDocs)}</p>`}
                    </section>
                    ${viewWorkflowDetails(D)}
                </div>
                <aside class="ad-detail-side">
                    ${viewWorkflowPanel(D)}
                    ${viewTimeline(D)}
                </aside>
            </div>`;
    }

    /* ---------- workflow panel: actions come from the server, which checks each one again ---------- */
    const can = (permission) => Boolean(state.me?.permissions?.includes(permission));
    const ACTION_ICON = {
        assign: 'user', reassign: 'users', startVerification: 'eye', requestCorrections: 'edit', verify: 'check', assignReviewers: 'users',
        submitEvaluation: 'award', completeAcademicReview: 'check', departmentRecommendation: 'building', forwardToCommittee: 'send',
        scheduleInterview: 'calendar', decide: 'shield', addCondition: 'plus', promote: 'up', changeWaitlistRank: 'sort', enroll: 'cap',
        return: 'back', comment: 'edit',
    };
    const PRIMARY_ACTIONS = new Set(['startVerification', 'verify', 'completeAcademicReview', 'forwardToCommittee', 'decide', 'enroll', 'promote', 'assign', 'submitEvaluation']);
    const pill = (tone, text, icon = '') => `<span class="ad-pill ad-pill--${tone}">${icon ? ic(icon) : ''}${esc(text)}</span>`;
    const statusPillOf = (status) => pill(STATUS_TONE[status] || 'neutral', statusLabel(status));
    const DOC_TONE = { Approved: 'meets', Waived: 'meets', Rejected: 'below', PendingReview: 'stage1', Uploaded: 'neutral', Expired: 'neutral' };

    // A command: sends the version the page shows (If-Match), so a change made meanwhile by someone else is caught,
    // and one Idempotency-Key per form, so a double click or a retry after a network error is applied once.
    async function command(method, url, body, key) {
        const headers = { 'X-Requested-With': 'fetch', Accept: 'application/json', 'Content-Type': 'application/json', 'Idempotency-Key': key };
        const version = state.detail?.workflow?.version;
        if (version !== undefined) headers['If-Match'] = String(version);
        let res;
        try { res = await fetch(url, { method, headers, credentials: 'same-origin', body: JSON.stringify(body ?? {}) }); } catch { throw new G.ApiError(0, null); }
        const data = res.status === 204 ? null : await res.json().catch(() => null);
        if (res.status === 401) signedOut();
        if (!res.ok) throw new G.ApiError(res.status, data);
        return data;
    }
    const newKey = () => (crypto.randomUUID ? crypto.randomUUID() : `${Date.now()}-${Math.random().toString(16).slice(2)}`);

    // Local date-time input → ISO, and a date (end of that day, local time) → ISO.
    const isoFromLocal = (v) => (v ? new Date(v).toISOString() : null);
    const isoEndOfDay = (v) => (v ? new Date(`${v}T23:59:00`).toISOString() : null);

    function field(f) {
        const id = `ad-w-${f.name}`;
        const req = f.required ? ' required' : '';
        const label = `<label class="ad-label-sm" for="${id}">${esc(f.label)}</label>`;
        const hint = f.hint ? `<p class="ad-hint" id="${id}-hint">${esc(f.hint)}</p>` : '';
        const msg = `<p class="ad-field-msg" id="${id}-msg" hidden></p>`;
        const described = `aria-describedby="${id}-msg${f.hint ? ` ${id}-hint` : ''}"`;
        let control;
        switch (f.type) {
            case 'textarea':
                control = `<textarea class="ad-input ad-textarea" id="${id}" name="${f.name}" rows="${f.rows || 3}" maxlength="${f.max || 4000}"${req} ${described}>${esc(f.value ?? '')}</textarea>`;
                break;
            case 'select':
                control = `<select class="ad-input" id="${id}" name="${f.name}"${req} ${described}>${f.required ? '' : '<option value=""></option>'}${f.options.map(([v, l]) => `<option value="${esc(v)}"${String(f.value ?? '') === String(v) ? ' selected' : ''}>${esc(l)}</option>`).join('')}</select>`;
                break;
            case 'checkbox':
                return `<div class="ad-field" data-field="${f.name}"><label class="ad-check"><input type="checkbox" name="${f.name}"${f.value ? ' checked' : ''}><span>${esc(f.label)}</span></label>${hint}${msg}</div>`;
            case 'checks':
                return `<fieldset class="ad-field ad-checks" data-field="${f.name}"><legend class="ad-label-sm">${esc(f.label)}</legend>
                    ${f.options.length ? f.options.map(([v, l]) => `<label class="ad-check"><input type="checkbox" name="${f.name}" value="${esc(v)}"${(f.value || []).includes(v) ? ' checked' : ''}><span>${esc(l)}</span></label>`).join('') : `<p class="ad-hint">${esc(X.noStaff)}</p>`}
                    ${hint}${msg}</fieldset>`;
            default:
                control = `<input class="ad-input" id="${id}" name="${f.name}" type="${f.type || 'text'}" value="${esc(f.value ?? '')}"${f.attrs ? ` ${f.attrs}` : ''}${req} ${described}>`;
        }
        return `<div class="ad-field" data-field="${f.name}">${label}${control}${hint}${msg}</div>`;
    }

    // A form in a modal dialog. submit(values) does the call; field errors from the server are shown next to their fields.
    function actionDialog({ title, lead = '', fields = [], ok, tone = 'primary', submit }) {
        const d = document.createElement('dialog');
        d.className = 'ad-dialog ad-dialog--form';
        d.dir = DIR;
        d.setAttribute('aria-labelledby', 'ad-dlg-title');
        d.innerHTML = `
            <form class="ad-dlg-form" novalidate>
                <h2 class="ad-dlg-title" id="ad-dlg-title">${esc(title)}</h2>
                ${lead ? `<p class="ad-dlg-text">${esc(lead)}</p>` : ''}
                ${fields.map(field).join('')}
                <p class="ad-form-msg" data-dlg-msg role="alert" hidden></p>
                <div class="ad-dlg-actions">
                    <button type="button" class="ad-btn ad-btn--ghost" data-close>${esc(A.cancel)}</button>
                    <button type="submit" class="ad-btn ad-btn--${tone}">${esc(ok || A.confirm)}</button>
                </div>
            </form>`;
        document.body.append(d);
        const form = d.querySelector('form');
        const msg = form.querySelector('[data-dlg-msg]');
        const show = (name, text) => {
            const wrap = form.querySelector(`[data-field="${CSS.escape(name)}"]`);
            const m = wrap?.querySelector('.ad-field-msg');
            if (!m) return false;
            m.textContent = text || '';
            m.hidden = !text;
            wrap.classList.toggle('is-invalid', Boolean(text));
            return true;
        };
        const values = () => Object.fromEntries(fields.map((f) => {
            const el = form.elements[f.name];
            if (f.type === 'checkbox') return [f.name, Boolean(el?.checked)];
            if (f.type === 'checks') return [f.name, [...form.querySelectorAll(`input[name="${CSS.escape(f.name)}"]:checked`)].map((x) => x.value)];
            const v = (el?.value ?? '').trim();
            if (f.type === 'number') return [f.name, v === '' ? null : Number(v)];
            return [f.name, v];
        }));
        d.querySelector('[data-close]').addEventListener('click', () => d.close());
        d.addEventListener('close', () => d.remove());
        form.addEventListener('submit', async (e) => {
            e.preventDefault();
            fields.forEach((f) => show(f.name, ''));
            msg.hidden = true;
            const v = values();
            const missing = fields.filter((f) => f.required && (Array.isArray(v[f.name]) ? !v[f.name].length : v[f.name] === '' || v[f.name] === null));
            if (missing.length) {
                missing.forEach((f) => show(f.name, X.err.required));
                form.querySelector('.is-invalid input, .is-invalid select, .is-invalid textarea')?.focus();
                return;
            }
            const btn = form.querySelector('[type="submit"]');
            btn.disabled = true;
            try {
                await submit(v);
                d.close();
            } catch (err) {
                btn.disabled = false;
                if (err.status === 401) { d.close(); return; }
                if (err.code === 'staleVersion') { d.close(); announce(X.err.staleVersion); reloadDetail(X.err.staleVersion); return; }
                let shown = false;
                Object.entries(err.errors || {}).forEach(([k, code]) => {
                    const name = k.split('.')[0].split('[')[0];
                    if (show(name, X.err[code] || A.staffErr[code] || X.err.invalid)) shown = true;
                });
                if (!shown) {
                    msg.textContent = err.status === 0 ? A.err.network : X.err[err.code] || (Object.values(err.errors || {}).map((c) => X.err[c] || c).join(' ') || A.actionFailed);
                    msg.hidden = false;
                }
                form.querySelector('.is-invalid input, .is-invalid select, .is-invalid textarea')?.focus();
            }
        });
        d.showModal();
        (form.querySelector('input, select, textarea') || form.querySelector('[type="submit"]')).focus();
    }

    async function reloadDetail(message = A.saved) {
        const id = state.detail?.item.id;
        if (!id) return;
        await loadDetail(id);
        announce(message);
        const m = root.querySelector('[data-review-msg]');
        if (m && message !== A.saved) { m.textContent = message; m.hidden = false; }
        loadNotif();
    }

    async function eligible(role) {
        try {
            const r = await call('GET', `/api/applications/${state.detail.item.id}/eligible-staff?role=${role}`);
            return r.items.map((x) => [String(x.staffUserId), `${x.name}${x.available ? '' : ' ⚠'} · ${role === 'AdmissionOfficer' ? x.openApplications : role === 'AcademicReviewer' ? x.pendingEvaluations : x.pendingInterviews}`]);
        } catch { return []; }
    }

    const opts = (values, labels) => (values || []).map((v) => [v, labels?.[v] || statusLabel(v)]);
    const docTitles = () => { const t = Object.fromEntries(docList(null).map((x) => [x.key, x.title])); t.transcriptExtra = A.extraTranscript; return t; };

    // What each action asks for, and the body it sends.
    async function actionSpec(a) {
        const W = state.detail.workflow;
        const F = X.f;
        const reason = (required = true, label = F.reason) => ({ name: 'reason', type: 'textarea', label, required });
        switch (a.action) {
            case 'assign':
            case 'reassign':
                return {
                    fields: [{ name: 'staffUserId', type: 'select', label: F.staff, required: true, options: await eligible('AdmissionOfficer') },
                        reason(a.action === 'reassign'), { name: 'override', type: 'checkbox', label: F.override }],
                    body: (v) => ({ staffUserId: Number(v.staffUserId), reason: v.reason || null, override: v.override }),
                };
            case 'startVerification': case 'completeAcademicReview':
                return { lead: X.confirmSimple, fields: [], body: () => ({}) };
            case 'verify': case 'forwardToCommittee':
                return { lead: X.confirmSimple, fields: [{ name: 'comment', type: 'textarea', label: F.comment }], body: (v) => ({ comment: v.comment || null }) };
            case 'requestCorrections': {
                const titles = docTitles();
                const docs = (W.documents || []).filter((x) => x.isCurrent).map((x) => [x.key, titles[x.key] || x.key]);
                return {
                    fields: [{ name: 'instructions', type: 'textarea', label: F.instructions, required: true, rows: 4 },
                        { name: 'docs', type: 'checks', label: F.docs, options: docs },
                        { name: 'fields', type: 'text', label: F.fields, attrs: 'dir="ltr" placeholder="gpa, langScore"' },
                        { name: 'deadline', type: 'date', label: F.deadline },
                        { name: 'internalNote', type: 'textarea', label: F.internalNote, rows: 2 }],
                    body: (v) => ({
                        instructions: v.instructions, internalNote: v.internalNote || null, deadline: isoEndOfDay(v.deadline),
                        items: [...v.docs.map((key) => ({ kind: 'Document', key })),
                            ...v.fields.split(/[,،\s]+/).filter(Boolean).map((key) => ({ kind: 'Field', key }))],
                    }),
                };
            }
            case 'assignReviewers':
                return {
                    fields: [{ name: 'reviewerIds', type: 'checks', label: F.reviewers, required: true, options: await eligible('AcademicReviewer') },
                        { name: 'reason', type: 'textarea', label: F.comment, rows: 2 }],
                    body: (v) => ({ reviewerIds: v.reviewerIds.map(Number), reason: v.reason || null }),
                };
            case 'submitEvaluation': {
                const criteria = W.settings.criteria || [];
                return {
                    fields: [...criteria.map((c) => ({ name: `score_${c.key}`, type: 'number', required: true, label: `${IS_EN ? c.nameEn : c.nameAr} (${X.weight(c.weight, c.maxScore)})`, attrs: `min="0" max="${c.maxScore}" step="0.5" inputmode="decimal" dir="ltr"` })),
                        { name: 'recommendation', type: 'select', label: F.recommendation, required: true, options: opts(['RecommendAcceptance', 'RecommendConditionalAcceptance', 'RecommendRejection', 'RecommendInterview'], X.opts.recommendation) },
                        { name: 'comments', type: 'textarea', label: F.comments, rows: 3 }],
                    body: (v) => ({ scores: Object.fromEntries(criteria.map((c) => [c.key, v[`score_${c.key}`]])), recommendation: v.recommendation, comments: v.comments || null }),
                };
            }
            case 'departmentRecommendation':
                return {
                    fields: [{ name: 'recommendation', type: 'select', label: F.recommendation, required: true, options: opts(a.options, X.opts.recommendation) },
                        { name: 'comments', type: 'textarea', label: F.comments, rows: 3 }],
                    body: (v) => ({ recommendation: v.recommendation, comments: v.comments || null }),
                };
            case 'scheduleInterview':
                return {
                    fields: [{ name: 'startsAt', type: 'datetime-local', label: F.startsAt, required: true },
                        { name: 'durationMinutes', type: 'number', label: F.duration, value: 30, attrs: 'min="10" max="240" step="5" dir="ltr"' },
                        { name: 'mode', type: 'select', label: F.mode, required: true, options: opts(['Online', 'InPerson'], X.opts.mode) },
                        { name: 'meetingUrl', type: 'url', label: F.meetingUrl, attrs: 'dir="ltr" placeholder="https://"' },
                        { name: 'location', type: 'text', label: F.location },
                        { name: 'interviewerIds', type: 'checks', label: F.interviewers, required: true, options: await eligible('Interviewer') }],
                    body: (v) => ({
                        startsAt: isoFromLocal(v.startsAt), durationMinutes: v.durationMinutes, mode: v.mode, timeZone: 'Asia/Kuwait',
                        meetingUrl: v.meetingUrl || null, location: v.location || null, interviewerIds: v.interviewerIds.map(Number),
                    }),
                };
            case 'decide':
                return {
                    tone: 'primary',
                    fields: [{ name: 'outcome', type: 'select', label: F.outcome, required: true, options: opts(a.options, X.opts.outcome) },
                        { name: 'internalJustification', type: 'textarea', label: F.justification, required: true, rows: 3 },
                        { name: 'applicantMessage', type: 'textarea', label: F.applicantMessage, rows: 2 },
                        { name: 'condTitle', type: 'text', label: F.condTitle, hint: X.conditionalOnly },
                        { name: 'condDescription', type: 'textarea', label: F.condDescription, rows: 2 },
                        { name: 'condDeadline', type: 'date', label: F.condDeadline },
                        { name: 'mandatory', type: 'checkbox', label: F.mandatory, value: true }],
                    body: (v) => ({
                        outcome: v.outcome, internalJustification: v.internalJustification, applicantMessage: v.applicantMessage || null,
                        conditions: v.outcome === 'ConditionallyAccepted' && v.condTitle
                            ? [{ title: v.condTitle, description: v.condDescription || null, deadline: isoEndOfDay(v.condDeadline), mandatory: v.mandatory }] : null,
                    }),
                };
            case 'addCondition':
                return {
                    fields: [{ name: 'title', type: 'text', label: F.condTitle, required: true },
                        { name: 'description', type: 'textarea', label: F.condDescription, rows: 2 },
                        { name: 'deadline', type: 'date', label: F.condDeadline },
                        { name: 'kind', type: 'select', label: F.kind, required: true, options: opts(['Enrollment', 'Admission'], X.opts.condKind) },
                        { name: 'mandatory', type: 'checkbox', label: F.mandatory, value: true }],
                    body: (v) => ({ title: v.title, description: v.description || null, deadline: isoEndOfDay(v.deadline), kind: v.kind, mandatory: v.mandatory }),
                };
            case 'promote':
                return { fields: [{ name: 'internalJustification', type: 'textarea', label: F.justificationPromote, rows: 3 }], body: (v) => ({ outcome: 'Accepted', internalJustification: v.internalJustification || null }) };
            case 'changeWaitlistRank':
                return {
                    fields: [{ name: 'rank', type: 'number', label: F.rank, required: true, attrs: 'min="1" step="1" dir="ltr"' }, reason()],
                    body: (v) => ({ rank: v.rank, reason: v.reason }),
                };
            case 'enroll':
                return {
                    fields: [{ name: 'studentId', type: 'text', label: F.studentId, required: true, attrs: 'dir="ltr" maxlength="20" autocomplete="off"' },
                        { name: 'notes', type: 'textarea', label: F.notes, rows: 2 }],
                    body: (v) => ({ studentId: v.studentId, notes: v.notes || null }),
                };
            case 'return':
                return {
                    tone: 'ghost',
                    fields: [{ name: 'toStatus', type: 'select', label: F.toStatus, required: true, options: opts(a.options) }, reason()],
                    body: (v) => ({ toStatus: v.toStatus, reason: v.reason }),
                };
            case 'comment':
                return {
                    fields: [{ name: 'kind', type: 'select', label: F.noteKind, required: true, options: opts(a.options, X.opts.noteKind) },
                        { name: 'body', type: 'textarea', label: F.body, required: true, rows: 4 }],
                    body: (v) => ({ kind: v.kind, body: v.body }),
                };
            case 'approveDocument':
                return { fields: [{ name: 'note', type: 'textarea', label: F.note, rows: 2 }], body: (v) => ({ note: v.note || null }) };
            case 'rejectDocument':
                return { tone: 'reject-solid', fields: [reason(true, F.rejectReason), { name: 'note', type: 'textarea', label: F.note, rows: 2 }], body: (v) => ({ reason: v.reason, note: v.note || null }) };
            case 'waiveDocument': case 'cancelInterview': case 'waiveCondition':
                return { fields: [reason()], body: (v) => ({ reason: v.reason }) };
            case 'rescheduleInterview':
                return { fields: [{ name: 'startsAt', type: 'datetime-local', label: F.startsAt, required: true }, reason()], body: (v) => ({ startsAt: isoFromLocal(v.startsAt), reason: v.reason }) };
            case 'recordAttendance':
                return { fields: [{ name: 'attended', type: 'checkbox', label: F.attended, value: true }], body: (v) => ({ attended: v.attended }) };
            case 'submitInterviewEvaluation':
                return {
                    fields: [{ name: 'score', type: 'number', label: F.score, required: true, attrs: 'min="0" max="10" step="0.5" dir="ltr"' },
                        { name: 'recommendation', type: 'select', label: F.recommendation, required: true, options: opts(['RecommendAcceptance', 'RecommendConditionalAcceptance', 'RecommendRejection'], X.opts.recommendation) },
                        { name: 'comments', type: 'textarea', label: F.comments, rows: 3 }],
                    body: (v) => ({ score: v.score, recommendation: v.recommendation, comments: v.comments || null }),
                };
            case 'verifyCondition':
                return {
                    fields: [{ name: 'approved', type: 'checkbox', label: F.approved, value: true }, { name: 'comments', type: 'textarea', label: F.comments, rows: 2 },
                        { name: 'feedback', type: 'textarea', label: F.feedback, rows: 2 }],
                    body: (v) => ({ approved: v.approved, comments: v.comments || null, feedback: v.feedback || null }),
                };
            default:
                return null;
        }
    }

    async function openAction(a) {
        const spec = await actionSpec(a);
        if (!spec) return;
        const key = newKey();
        actionDialog({
            title: X.act[a.action] || a.action,
            lead: spec.lead,
            fields: spec.fields,
            ok: X.act[a.action] || A.confirm,
            tone: spec.tone || 'primary',
            submit: async (v) => { await command(a.method, a.href, spec.body(v), key); await reloadDetail(); },
        });
    }

    const findAction = (name, target) => state.detail?.workflow?.availableActions.find((a) => a.action === name && (target ? String(a.targetId) === String(target) : !a.targetId));
    const targetButtons = (targetId, names) => (state.detail?.workflow?.availableActions || [])
        .filter((a) => String(a.targetId) === String(targetId) && names.includes(a.action))
        .map((a) => `<button type="button" class="ad-btn ad-btn--${a.action.startsWith('reject') ? 'reject' : 'ghost'} ad-btn--sm" data-act="wf-action" data-action="${a.action}" data-target="${targetId}">${esc(X.act[a.action] || a.action)}</button>`)
        .join('');

    function viewWorkflowPanel(D) {
        const W = D.workflow;
        const general = W.availableActions.filter((a) => !a.targetId && a.action !== 'comment');
        const buttons = general.map((a) => `
            <button type="button" class="ad-btn ${PRIMARY_ACTIONS.has(a.action) ? 'ad-btn--primary' : 'ad-btn--ghost'} ad-btn--block" data-act="wf-action" data-action="${a.action}">
                ${ic(ACTION_ICON[a.action] || 'next')}<span>${esc(X.act[a.action] || a.action)}</span>
            </button>`).join('');
        // What is held up and why; "nothing to send back" is left out, as it asks nothing of anyone.
        const waiting = W.blockedActions.filter((b) => b.reason !== 'noReturnAvailable')
            .map((b) => `<li>${ic('info')}<span>${esc(X.act[b.action] || b.action)}: ${esc(X.reasons[b.reason] || b.reason)}</span></li>`).join('');
        const seats = W.seats ? `<p class="ad-sub-text">${esc(X.seats(fmtNum(W.seats.taken), W.seats.capacity === null ? null : fmtNum(W.seats.capacity)))}</p>` : '';
        const waitlist = W.waitlist && W.waitlist.status === 'Active' ? `<p class="ad-sub-text">${esc(X.waitlist(fmtNum(W.waitlist.rank), fmtNum(W.waitlist.of)))}</p>` : '';
        return `
            <section class="ad-card ad-sec ad-review" aria-labelledby="ad-review-title">
                <h3 class="ad-sec-title" id="ad-review-title">${ic('shield')}<span>${esc(X.title)}</span></h3>
                <p class="ad-wf-status">${statusPillOf(W.status)}<span class="ad-sub-text">${esc(W.statusChangedAt ? fmtWhen(W.statusChangedAt) : '')}</span></p>
                <p class="ad-wf-officer">${ic('user')}<span>${esc(X.officer)}: ${W.officer ? `<bdi>${esc(W.officer.name)}</bdi>` : esc(X.unassigned)}</span></p>
                ${seats}${waitlist}
                <h4 class="ad-wf-h">${esc(X.actions)}</h4>
                ${buttons ? `<div class="ad-review-actions">${buttons}</div>` : `<p class="ad-muted">${esc(X.noActions)}</p>`}
                ${waiting ? `<ul class="ad-wf-waiting">${waiting}</ul>` : ''}
                <p class="ad-form-msg" data-review-msg role="alert" hidden></p>
            </section>`;
    }

    function viewWorkflowDetails(D) {
        const W = D.workflow;
        const parts = [];
        const ev = W.evaluations;
        if (ev && (ev.assigned || ev.items.length)) {
            const items = ev.items.map((x) => `
                <li class="ad-wf-item">
                    <p><strong><bdi>${esc(x.reviewer || '')}</bdi></strong> · ${esc(X.opts.recommendation[x.recommendation] || x.recommendation || '')}${x.weightedScore !== null && x.weightedScore !== undefined ? ` · ${fmtNum(x.weightedScore, 1)} / 100` : ''}</p>
                    ${x.comments ? `<p class="ad-sub-text"><bdi>${esc(x.comments)}</bdi></p>` : ''}
                </li>`).join('');
            parts.push(`
                <section class="ad-card ad-sec"><h3 class="ad-sec-title">${ic('award')}<span>${esc(X.sections.evaluations)}</span></h3>
                    <p class="ad-sub-text">${esc(X.evalCount(fmtNum(ev.submitted), fmtNum(Math.max(ev.assigned, ev.required))))}${ev.averageScore !== null && ev.averageScore !== undefined ? ` · ${esc(X.average(fmtNum(ev.averageScore, 1)))}` : ''}${ev.hidden ? ` · ${esc(X.hiddenEvals(fmtNum(ev.hidden)))}` : ''}</p>
                    ${items ? `<ul class="ad-wf-list">${items}</ul>` : ''}
                </section>`);
        }
        if (W.interviews?.length) {
            parts.push(`
                <section class="ad-card ad-sec"><h3 class="ad-sec-title">${ic('calendar')}<span>${esc(X.sections.interviews)}</span></h3>
                    <ul class="ad-wf-list">${W.interviews.map((i) => `
                        <li class="ad-wf-item">
                            <p><strong>${esc(fmtWhen(i.startsAt))}</strong> · ${esc(X.opts.mode[i.mode] || i.mode)} · ${esc(X.interviewStatus[i.status] || i.status)}</p>
                            <p class="ad-sub-text">${i.participants.map((p) => `<bdi>${esc(p.name || '')}</bdi>${p.score !== null && p.score !== undefined ? ` (${fmtNum(p.score, 1)})` : ''}`).join(' · ')}</p>
                            <div class="ad-wf-buttons">${targetButtons(i.id, ['rescheduleInterview', 'cancelInterview', 'recordAttendance', 'submitInterviewEvaluation'])}</div>
                        </li>`).join('')}</ul>
                </section>`);
        }
        const decision = W.decisions?.find((x) => x.isCurrent);
        const offer = W.offers?.[0];
        if (decision || offer || W.enrollment) {
            parts.push(`
                <section class="ad-card ad-sec"><h3 class="ad-sec-title">${ic('shield')}<span>${esc(X.sections.decision)}</span></h3>
                    ${decision ? `<p>${esc(X.opts.outcome[decision.outcome] || decision.outcome)} · ${esc(fmtWhen(decision.decidedAt))}${decision.decidedBy ? ` · ${esc(A.by)} <bdi>${esc(decision.decidedBy)}</bdi>` : ''}</p>
                        ${decision.internalJustification ? `<p class="ad-sub-text"><bdi>${esc(decision.internalJustification)}</bdi></p>` : ''}` : ''}
                    ${offer ? `<p class="ad-sub-text">${esc(X.offer(X.offerStatus[offer.status] || offer.status, fmtStamp(offer.expiresAt)))}</p>` : ''}
                    ${W.enrollment ? `<p>${ic('cap')} <bdi dir="ltr">${esc(W.enrollment.studentId)}</bdi> · ${esc(fmtWhen(W.enrollment.enrolledAt))}</p>` : ''}
                </section>`);
        }
        if (W.conditions?.length) {
            parts.push(`
                <section class="ad-card ad-sec"><h3 class="ad-sec-title">${ic('check')}<span>${esc(X.sections.conditions)}</span></h3>
                    <ul class="ad-wf-list">${W.conditions.map((c) => `
                        <li class="ad-wf-item">
                            <p><strong><bdi>${esc(c.title)}</bdi></strong> · ${esc(X.condStatus[c.status] || c.status)}${c.deadline ? ` · ${esc(X.due(fmtStamp(c.deadline)))}` : ''}</p>
                            ${c.evidenceNote ? `<p class="ad-sub-text">${esc(c.evidenceNote)}</p>` : ''}
                            ${c.evidenceDocumentId ? `<p><a href="/api/admin/documents/${c.evidenceDocumentId}" target="_blank" rel="noopener">${esc(A.openDoc)}</a></p>` : ''}
                            <div class="ad-wf-buttons">${targetButtons(c.id, ['verifyCondition', 'waiveCondition'])}</div>
                        </li>`).join('')}</ul>
                </section>`);
        }
        if (W.corrections?.length) {
            parts.push(`
                <section class="ad-card ad-sec"><h3 class="ad-sec-title">${ic('edit')}<span>${esc(X.sections.corrections)}</span></h3>
                    <ul class="ad-wf-list">${W.corrections.map((c) => `
                        <li class="ad-wf-item">
                            <p><strong>${esc(X.correctionStatus[c.status] || c.status)}</strong> · ${esc(fmtWhen(c.requestedAt))} · ${esc(X.due(fmtStamp(c.deadline)))}</p>
                            <p class="ad-sub-text"><bdi>${esc(c.instructions)}</bdi></p>
                            ${c.internalNote ? `<p class="ad-sub-text">${ic('info')} ${esc(c.internalNote)}</p>` : ''}
                        </li>`).join('')}</ul>
                </section>`);
        }
        const note = findAction('comment');
        const comments = (W.comments || []).map((c) => `
            <li class="ad-wf-item">
                <p><strong><bdi>${esc(c.author === 'applicant' ? X.by.Applicant : c.author || '')}</bdi></strong> · ${esc(X.opts.noteKind[c.kind] || c.kind)} · <span class="ad-sub-text">${esc(fmtWhen(c.createdAt))}</span></p>
                <p class="ad-wf-body"><bdi>${esc(c.body)}</bdi></p>
            </li>`).join('');
        parts.push(`
            <section class="ad-card ad-sec"><h3 class="ad-sec-title">${ic('mail')}<span>${esc(X.sections.comments)}</span></h3>
                ${comments ? `<ul class="ad-wf-list">${comments}</ul>` : `<p class="ad-muted">${esc(X.noComments)}</p>`}
                ${note ? `<button type="button" class="ad-btn ad-btn--ghost ad-btn--sm" data-act="wf-action" data-action="comment">${ic('plus')}<span>${esc(X.act.comment)}</span></button>` : ''}
            </section>`);
        return parts.join('');
    }

    function viewTimeline(D) {
        const items = [...(D.workflow?.timeline || [])].reverse().map((e) => {
            const text = e.to && e.from && e.to !== e.from ? X.move(statusLabel(e.from), statusLabel(e.to)) : '';
            const name = X.events[e.action] || e.action.replace(/([a-z])([A-Z])/g, '$1 $2').toLowerCase().replace(/^./, (c) => c.toUpperCase());
            const who = e.actorType === 'Staff' ? e.by : X.by[e.actorType] || '';
            return `<li><span class="ad-hist-dot ad-hist-dot--${esc(e.visibility === 'Applicant' ? 'submitted' : 'stage')}" aria-hidden="true"></span>
                <p class="ad-hist-text">${esc(name)}${text ? ` · ${esc(text)}` : ''}</p>
                ${e.reason ? `<p class="ad-hist-meta"><bdi>${esc(e.reason)}</bdi></p>` : ''}
                <p class="ad-hist-meta">${esc(fmtWhen(e.at))}${who ? ` · ${esc(A.by)} <bdi>${esc(who)}</bdi>` : ''}</p></li>`;
        }).join('');
        return `<section class="ad-card ad-sec"><h3 class="ad-sec-title">${ic('clock')}<span>${esc(A.sections.history)}</span></h3><ol class="ad-history">${items}</ol></section>`;
    }

    /* ---------- page: overview ---------- */
    function viewOverview() {
        if (state.pageError) return `<div class="ad-card ad-empty" role="alert"><p>${esc(state.pageError)}</p></div>`;
        const O = state.overview;
        if (!O) return `<p class="ad-muted">${esc(A.loading)}</p>`;
        const t = O.totals;
        const tile = (key, icon, tone) => `
            <div class="ad-tile ad-tile--${tone}"><dt>${ic(icon)}<span>${esc(A.kpi[key])}</span></dt><dd>${fmtNum(t[key])}</dd></div>`;
        const counts = WAITING_GROUPS.map((g) => O.groups?.[g] ?? 0);
        const waiting = counts.reduce((a, b) => a + b, 0);
        const max = Math.max(1, ...counts);
        const bars = counts.map((n, i) => {
            const pct = waiting ? Math.round((n / waiting) * 100) : 0;
            const name = X.groups[WAITING_GROUPS[i]];
            const label = A.stageBar(name, fmtNum(n), fmtNum(pct));
            return `
                <li><a class="ad-bar-row" href="#/applications?status=${WAITING_GROUPS[i]}" aria-label="${esc(label)}">
                    <span class="ad-bar-name">${esc(name)}</span>
                    <span class="ad-bar-track"><span class="ad-bar" style="inline-size: calc((100% - 3.5rem) * ${(n / max).toFixed(4)})"></span><span class="ad-bar-value">${fmtNum(n)}</span></span>
                    <span class="ad-tip" aria-hidden="true">${esc(label)}</span>
                </a></li>`;
        }).join('');
        const prog = O.programs.map((x) => {
            const p = programById(x.program);
            return `
                <tr>
                    <th scope="row"><a href="#/applications?program=${esc(x.program)}">${esc(p ? p.name[LANG] : x.program)}</a><span class="ad-sub-text">${esc(p ? COLLEGES[p.college][LANG] : '')}</span></th>
                    <td>${fmtNum(x.seats)}</td><td>${fmtNum(x.submitted)}</td><td>${fmtNum(x.pending)}</td>
                    <td>${fmtNum(x.accepted)}</td><td>${fmtNum(x.rejected)}</td><td>${fmtNum(x.meets)}</td>
                    <td>${x.avgGpa === null ? '—' : fmtNum(x.avgGpa, 2)}</td>
                </tr>`;
        }).join('');
        const recent = O.recent.map((it) => `
            <li><a class="ad-recent" href="#/applications/${it.id}">
                <span class="ad-req ad-req--sm"><span aria-hidden="true">#</span>${fmtNum(it.number)}</span>
                <span class="ad-recent-text"><bdi>${esc(it.name)}</bdi><span class="ad-sub-text">${esc(programById(it.program)?.name[LANG] || '')} · ${esc(fmtStamp(it.submittedAt))}</span></span>
                ${statusPill(it)}
            </a></li>`).join('');
        return `
            <dl class="ad-tiles">
                ${tile('submitted', 'files', 'navy')}${tile('pending', 'clock', 'gold')}${tile('accepted', 'check', 'good')}
                ${tile('rejected', 'close', 'critical')}${tile('meets', 'award', 'teal')}${tile('drafts', 'edit', 'muted')}
            </dl>
            <div class="ad-overview">
                <section class="ad-card ad-sec" aria-labelledby="ad-stages-title">
                    <h2 class="ad-sec-title" id="ad-stages-title">${ic('sort')}<span>${esc(A.stagesTitle)}</span></h2>
                    <p class="ad-sec-sub">${esc(waiting ? A.stagesSub : A.stagesEmpty)}</p>
                    ${waiting ? `<ul class="ad-bars">${bars}</ul>` : ''}
                </section>
                <section class="ad-card ad-sec" aria-labelledby="ad-recent-title">
                    <h2 class="ad-sec-title" id="ad-recent-title">${ic('inbox')}<span>${esc(A.recentTitle)}</span></h2>
                    <ul class="ad-recent-list">${recent}</ul>
                    <a class="ad-more" href="#/applications">${esc(A.showAll)}${ic('next')}</a>
                </section>
            </div>
            <section class="ad-card ad-sec" aria-labelledby="ad-programs-title">
                <h2 class="ad-sec-title" id="ad-programs-title">${ic('briefcase')}<span>${esc(A.programsTitle)}</span></h2>
                <div class="ad-table-wrap ad-table-wrap--plain" tabindex="0" role="region" aria-labelledby="ad-programs-title">
                    <table class="ad-table ad-table--compact">
                        <thead><tr>${Object.values(A.pcols).map((c) => `<th scope="col">${esc(c)}</th>`).join('')}</tr></thead>
                        <tbody>${prog}</tbody>
                    </table>
                </div>
            </section>`;
    }

    /* ---------- page: staff accounts ---------- */
    function viewStaff() {
        if (!can('admin.users')) return `<div class="ad-card ad-empty" role="alert"><p>${esc(A.forbidden)}</p></div>`;
        if (state.pageError) return `<div class="ad-card ad-empty" role="alert"><p>${esc(state.pageError)}</p></div>`;
        if (!state.staff) return `<p class="ad-muted">${esc(A.loading)}</p>`;
        const rows = state.staff.map((s) => `
            <tr>
                <th scope="row"><bdi>${esc(s.displayName)}</bdi>${s.id === state.me.id ? ` <span class="ad-sub-text">${esc(A.you)}</span>` : ''}</th>
                <td><bdi dir="ltr">${esc(s.userName)}</bdi></td>
                <td>${esc(rolesText(s))}</td>
                <td><span class="ad-pill ad-pill--${s.isActive ? 'meets' : 'below'}">${esc(s.isActive ? A.active : A.inactive)}</span></td>
                <td>${esc(s.lastSignInAt ? fmtWhen(s.lastSignInAt) : A.never)}</td>
                <td><button type="button" class="ad-btn ad-btn--ghost ad-btn--sm" data-act="staff-edit" data-id="${s.id}" aria-label="${esc(`${A.edit}: ${s.displayName}`)}">${ic('edit')}<span>${esc(A.edit)}</span></button></td>
            </tr>`).join('');
        return `
            <div class="ad-page-actions"><button type="button" class="ad-btn ad-btn--search" data-act="staff-add">${ic('plus')}<span>${esc(A.staffAdd)}</span></button></div>
            <div class="ad-table-wrap" tabindex="0" role="region" aria-labelledby="ad-title">
                <table class="ad-table ad-table--compact">
                    <thead><tr>${Object.values(A.staffCols).map((c) => `<th scope="col">${esc(c)}</th>`).join('')}</tr></thead>
                    <tbody>${rows}</tbody>
                </table>
            </div>`;
    }

    function staffDialog(user) {
        const isNew = !user;
        const self = user && user.id === state.me.id;
        const F = A.sf;
        const held = new Set(user?.roles || []);
        // Grants limited to a department or program keep their scope when the roles are saved again.
        const scopes = (r) => {
            const limited = (user?.grants || []).filter((g) => g.role === r && (g.department || g.program));
            return limited.length ? ` <span class="ad-sub-text">(${esc(F.scoped)} ${esc(limited.map((g) => g.program || g.department).join(', '))})</span>` : '';
        };
        const input = (k, label, type, value = '', hint = '', attrs = '') => `
            <div class="ad-field" data-field="${k}">
                <label class="ad-label-sm" for="ad-s-${k}">${esc(label)}</label>
                <input class="ad-input" id="ad-s-${k}" name="${k}" type="${type}" value="${esc(value)}" ${attrs} aria-describedby="ad-s-${k}-msg${hint ? ` ad-s-${k}-hint` : ''}">
                ${hint ? `<p class="ad-hint" id="ad-s-${k}-hint">${esc(hint)}</p>` : ''}
                <p class="ad-field-msg" id="ad-s-${k}-msg" hidden></p>
            </div>`;
        const d = document.createElement('dialog');
        d.className = 'ad-dialog ad-dialog--form';
        d.dir = DIR;
        d.setAttribute('aria-labelledby', 'ad-dlg-title');
        d.innerHTML = `
            <form class="ad-dlg-form" novalidate>
                <h2 class="ad-dlg-title" id="ad-dlg-title">${esc(isNew ? A.staffAdd : `${A.edit}: ${user.displayName}`)}</h2>
                ${input('displayName', F.displayName, 'text', user?.displayName, '', 'maxlength="80" autocomplete="off"')}
                ${isNew ? input('userName', F.userName, 'text', '', F.userNameHint, 'maxlength="40" autocomplete="off" dir="ltr" spellcheck="false"') : ''}
                <fieldset class="ad-field ad-checks" data-field="grants">
                    <legend class="ad-label-sm">${esc(F.roles)}</legend>
                    ${ROLE_ORDER.map((r) => `<label class="ad-check"><input type="checkbox" name="roles" value="${r}"${held.has(r) ? ' checked' : ''}${self ? ' disabled' : ''}><span>${esc(A.roles[r])}${scopes(r)}</span></label>`).join('')}
                    <p class="ad-hint">${esc(F.rolesHint)}</p>
                    <p class="ad-field-msg" hidden></p>
                </fieldset>
                ${input('email', F.email, 'email', user?.email || '', '', 'maxlength="254" autocomplete="off" dir="ltr"')}
                ${input('civilId', F.civilId, 'text', user?.civilId || '', F.civilIdHint, 'maxlength="12" inputmode="numeric" autocomplete="off" dir="ltr"')}
                ${input('maxWorkload', F.maxWorkload, 'number', user?.maxWorkload ?? '', '', 'min="0" max="1000" step="1" dir="ltr"')}
                ${isNew ? '' : `<label class="ad-check"><input type="checkbox" name="isAvailable"${user.isAvailable !== false ? ' checked' : ''}><span>${esc(F.available)}</span></label>`}
                ${isNew ? '' : `<label class="ad-check"><input type="checkbox" name="isActive"${user.isActive ? ' checked' : ''}${self ? ' disabled' : ''}><span>${esc(F.active)}</span></label>`}
                ${input('password', isNew ? F.password : F.newPassword, 'password', '', F.passwordHint, 'autocomplete="new-password"')}
                ${self ? `<p class="ad-hint">${esc(A.staffSelfNote)}</p>` : ''}
                <p class="ad-form-msg" data-dlg-msg role="alert" hidden></p>
                <div class="ad-dlg-actions">
                    <button type="button" class="ad-btn ad-btn--ghost" data-close>${esc(A.cancel)}</button>
                    <button type="submit" class="ad-btn ad-btn--primary">${esc(isNew ? F.create : F.save)}</button>
                </div>
            </form>`;
        document.body.append(d);
        const form = d.querySelector('form');
        const showField = (k, text) => {
            const wrap = form.querySelector(`[data-field="${k}"]`);
            const m = wrap?.querySelector('.ad-field-msg');
            if (!m) return false;
            m.textContent = text || '';
            m.hidden = !text;
            wrap.classList.toggle('is-invalid', Boolean(text));
            return true;
        };
        d.querySelector('[data-close]').addEventListener('click', () => d.close());
        d.addEventListener('close', () => d.remove());
        form.addEventListener('submit', async (e) => {
            e.preventDefault();
            ['displayName', 'userName', 'grants', 'password', 'email', 'civilId', 'maxWorkload'].forEach((k) => showField(k, ''));
            const msg = form.querySelector('[data-dlg-msg]');
            msg.hidden = true;
            const v = (k) => form.elements[k]?.value ?? '';
            const roles = [...form.querySelectorAll('input[name="roles"]:checked')].map((x) => x.value);
            const grants = roles.flatMap((r) => {
                const kept = (user?.grants || []).filter((g) => g.role === r);
                return kept.length ? kept.map((g) => ({ role: g.role, department: g.department, program: g.program })) : [{ role: r }];
            });
            const profile = { email: v('email').trim(), civilId: v('civilId').trim(), maxWorkload: v('maxWorkload') === '' ? 0 : Number(v('maxWorkload')) };
            const body = isNew
                ? { displayName: v('displayName'), userName: v('userName'), grants, password: v('password'), ...profile }
                : {
                    displayName: v('displayName'), ...profile, isAvailable: form.elements.isAvailable.checked,
                    ...(self ? {} : { grants, isActive: form.elements.isActive.checked }), ...(v('password') ? { password: v('password') } : {}),
                };
            const btn = form.querySelector('[type="submit"]');
            btn.disabled = true;
            try {
                await call(isNew ? 'POST' : 'PUT', isNew ? '/api/admin/staff' : `/api/admin/staff/${user.id}`, body);
                d.close();
                announce(A.staffSaved);
                if (self && body.password) { signedOut(); return; }   // the server ended this session
                loadPage('staff', '/api/admin/staff');
            } catch (err) {
                btn.disabled = false;
                if (err.status === 401) { d.close(); return; }
                let shown = false;
                Object.entries(err.errors || {}).forEach(([k, code]) => {
                    const name = k.startsWith('grants') || k === 'role' ? 'grants' : k;
                    if (showField(name, A.staffErr[code] || A.staffErr.required)) shown = true; else { msg.textContent = A.staffErr[code] || A.actionFailed; msg.hidden = false; }
                });
                if (!shown && msg.hidden) { msg.textContent = err.status === 0 ? A.err.network : A.actionFailed; msg.hidden = false; }
                form.querySelector('.is-invalid input, .is-invalid select')?.focus();
            }
        });
        d.showModal();
    }

    const ROLE_ORDER = ['AdmissionOfficer', 'AdmissionSupervisor', 'AcademicReviewer', 'DepartmentHead', 'Interviewer', 'AdmissionsCommittee', 'Registrar', 'SystemAdministrator'];
    const rolesText = (u) => (u.roles?.length ? ROLE_ORDER.filter((r) => u.roles.includes(r)).map((r) => A.roles[r]).join(IS_EN ? ', ' : '، ') : A.roles[u.role] || u.role);

    /* ---------- sign-in ---------- */
    function renderSignIn(message = '') {
        root.innerHTML = `
            <main class="ad-login" id="ad-main" tabindex="-1">
                <div class="ad-login-box">
                    <img class="ad-login-logo" src="assets/logo-${LANG}-white.png" alt="${esc(A.org)}" width="200" height="95">
                    <div class="ad-login-card">
                        <h1 class="ad-login-title">${esc(A.signInTitle)}</h1>
                        <p class="ad-login-lead">${esc(A.signInLead)}</p>
                        <form class="ad-login-form" data-form="signin" novalidate>
                            <div class="ad-field" data-field="userName">
                                <label class="ad-label-sm" for="ad-l-user">${esc(A.userName)}</label>
                                <input class="ad-input" id="ad-l-user" name="userName" autocomplete="username" dir="ltr" spellcheck="false" required>
                            </div>
                            <div class="ad-field" data-field="password">
                                <label class="ad-label-sm" for="ad-l-pass">${esc(A.password)}</label>
                                <input class="ad-input" id="ad-l-pass" name="password" type="password" autocomplete="current-password" required>
                            </div>
                            <p class="ad-form-msg" data-login-msg role="alert"${message ? '' : ' hidden'}>${esc(message)}</p>
                            <button type="submit" class="ad-btn ad-btn--primary ad-btn--block">${esc(A.signIn)}</button>
                        </form>
                    </div>
                    <p class="ad-login-links"><a href="${OTHER_PAGE}" hreflang="${IS_EN ? 'ar' : 'en'}" lang="${IS_EN ? 'ar' : 'en'}">${ic('globe')}<span>${esc(A.lang)}</span></a></p>
                </div>
            </main>`;
        document.title = `${A.signInTitle} | ${A.portal} — ${A.org}`;
        root.querySelector('#ad-l-user').focus();
    }

    async function signIn(form) {
        const msg = form.querySelector('[data-login-msg]');
        const user = form.elements.userName.value.trim();
        const pass = form.elements.password.value;
        msg.hidden = true;
        if (!user || !pass) {
            msg.textContent = A.err.required;
            msg.hidden = false;
            (user ? form.elements.password : form.elements.userName).focus();
            return;
        }
        const btn = form.querySelector('[type="submit"]');
        btn.disabled = true;
        btn.textContent = A.signingIn;
        try {
            state.me = await api('POST', '/api/admin/auth/signin', { userName: user, password: pass });
            start();
        } catch (err) {
            btn.disabled = false;
            btn.textContent = A.signIn;
            msg.textContent = err.status === 0 ? A.err.network : A.err[err.code] || A.err.signInError;
            msg.hidden = false;
            form.elements.password.value = '';
            form.elements.password.focus();
        }
    }

    function signedOut(message = A.err.sessionEnded) {
        if (!state.me) return;
        state.me = null;
        state.popup = '';
        document.querySelectorAll('dialog.ad-dialog').forEach((d) => d.close());
        renderSignIn(message);
    }

    /* ---------- rendering by route ---------- */
    function renderMain() {
        const main = root.querySelector('#ad-main');
        if (!main) return;
        const r = route();
        if (r.name === 'overview') main.innerHTML = viewOverview();
        else if (r.name === 'staff') main.innerHTML = viewStaff();
        else if (r.id) main.innerHTML = viewDetail();
        else main.innerHTML = viewApplications();
        document.title = `${titleOf(r)} | ${A.portal} — ${A.org}`;
    }

    let firstRoute = true;
    function onRoute() {
        if (!state.me) return;
        const r = route();
        state.popup = '';
        if (state.navOpen) setNavOpen(false);
        // Links such as #/applications?status=new set the search fields, then the address is tidied.
        if (r.name === 'applications' && !r.id && [...r.params.keys()].length) {
            state.filters = { ...blankFilters(), ...Object.fromEntries([...r.params].filter(([k]) => k in state.filters)) };
            state.applied = { ...state.filters };
            state.page = 1;
            history.replaceState(null, '', '#/applications');
        }
        renderTop();
        renderNavList();
        state.pageError = '';
        renderMain();
        if (r.name === 'applications' && r.id) loadDetail(r.id);
        else if (r.name === 'applications') loadList();
        else if (r.name === 'overview') loadPage('overview', '/api/admin/overview');
        else if (r.name === 'staff' && can('admin.users')) loadPage('staff', '/api/admin/staff');
        if (!firstRoute) {
            const main = root.querySelector('#ad-main');
            main?.focus({ preventScroll: true });
            main?.scrollTo?.(0, 0);
            window.scrollTo(0, 0);
        }
        firstRoute = false;
    }

    function start() {
        renderShell();
        firstRoute = true;
        onRoute();
        loadNotif();
        loadLookups();
    }

    /* ---------- events ---------- */
    root.addEventListener('click', (e) => {
        const b = e.target.closest('[data-act]');
        if (!b || !root.contains(b) || b.tagName === 'INPUT' || b.tagName === 'SELECT') return;
        const key = b.dataset.key;
        switch (b.dataset.act) {
            case 'collapse':
                state.navCollapsed = !state.navCollapsed;
                try { localStorage.setItem(NAV_KEY, state.navCollapsed ? 'collapsed' : 'open'); } catch { /* private mode */ }
                root.querySelector('#ad-app').classList.toggle('is-collapsed', state.navCollapsed);
                b.setAttribute('aria-pressed', String(state.navCollapsed));
                b.title = state.navCollapsed ? A.expand : A.collapse;
                break;
            case 'open-nav': setNavOpen(!state.navOpen); break;
            case 'close-nav': setNavOpen(false); root.querySelector('[data-act="open-nav"]')?.focus(); break;
            case 'group':
                state.groups[b.dataset.group] = !state.groups[b.dataset.group];
                renderNavList();
                break;
            case 'theme': {
                const html = document.documentElement;
                html.dataset.theme = html.dataset.theme === 'dark' ? 'light' : 'dark';
                try { localStorage.setItem('aasu-ga-theme', html.dataset.theme); } catch { /* private mode */ }
                b.setAttribute('aria-pressed', String(html.dataset.theme === 'dark'));
                break;
            }
            case 'notif':
            case 'user':
                state.popup = state.popup === b.dataset.act ? '' : b.dataset.act;
                renderTop();
                if (state.popup) root.querySelector(`#ad-${state.popup}-pop a, #ad-${state.popup}-pop button`)?.focus();
                break;
            case 'signout':
                api('POST', '/api/admin/auth/signout', {}).catch(() => {});
                signedOut('');
                break;
            case 'clear':
                state.filters = blankFilters();
                state.applied = blankFilters();
                state.page = 1;
                renderMain();
                renderNavList();
                root.querySelector('#ad-f-q')?.focus();
                loadList();
                break;
            case 'export': exportExcel(b); break;
            case 'reload': loadList(); break;
            case 'page': state.page = Number(b.dataset.page); loadList(); break;
            case 'number-sort':
                state.numberDir = state.numberDir === 'asc' ? 'desc' : 'asc';
                state.page = 1;
                loadList();
                break;
            case 'sort-add': addSort(key); break;
            case 'sort-remove': removeSort(key); break;
            case 'sort-dir':
                state.dirs[key] = state.dirs[key] === 'asc' ? 'desc' : 'asc';
                renderSort();
                root.querySelector(`.ad-chip[data-key="${key}"] .ad-chip-dir`)?.focus();
                if (state.sort.some((s) => s.key === key)) { state.page = 1; announce(A.sortUpdated); loadList(); }
                break;
            case 'sort-reset':
                state.sort = [];
                state.dirs = Object.fromEntries(Object.entries(SORT_KEYS).map(([k, v]) => [k, v.dir]));
                sortChanged(null);
                root.querySelector('.ad-zone--available .ad-chip-main')?.focus();
                break;
            case 'wf-action': {
                const a = findAction(b.dataset.action, b.dataset.target);
                if (a) openAction(a).catch(() => announce(A.actionFailed));
                break;
            }
            case 'staff-add': staffDialog(null); break;
            case 'staff-edit': staffDialog(state.staff.find((s) => s.id === Number(b.dataset.id))); break;
            case 'retry': boot(); break;
            default: break;
        }
    });

    // Close the pop-ups when clicking elsewhere.
    document.addEventListener('click', (e) => {
        if (state.popup && !e.target.closest('.ad-pop-wrap')) { state.popup = ''; renderTop(); }
    });

    root.addEventListener('submit', (e) => {
        const form = e.target.closest('form[data-form]');
        if (!form) return;
        e.preventDefault();
        if (form.dataset.form === 'signin') { signIn(form); return; }
        if (form.dataset.form === 'filters') {
            state.applied = { ...state.filters };
            state.page = 1;
            renderNavList();
            loadList();
        }
    });

    root.addEventListener('input', (e) => {
        const el = e.target;
        if (el.dataset.act === 'menu-search') { state.menuQuery = el.value; renderNavList(); return; }
        if (el.dataset.filter) state.filters[el.dataset.filter] = el.value;
    });
    root.addEventListener('change', (e) => {
        const el = e.target;
        if (el.dataset.filter) state.filters[el.dataset.filter] = el.value;
        if (el.dataset.act === 'page-size') {
            state.pageSize = Number(el.value);
            state.page = 1;
            loadList();
        }
    });

    root.addEventListener('keydown', (e) => {
        if (e.key === 'Escape') {
            if (state.popup) { const was = state.popup; state.popup = ''; renderTop(); root.querySelector(`[data-act="${was}"]`)?.focus(); return; }
            if (state.navOpen) { setNavOpen(false); root.querySelector('[data-act="open-nav"]')?.focus(); }
            return;
        }
        // Active sort cards: left / right arrow keys move the focused card.
        const main = e.target.closest?.('.ad-chip.is-active .ad-chip-main');
        if (!main || !['ArrowLeft', 'ArrowRight'].includes(e.key)) return;
        e.preventDefault();
        const i = state.sort.findIndex((s) => s.key === main.dataset.key);
        const later = (e.key === 'ArrowLeft') === (DIR === 'rtl');   // the list runs right-to-left in Arabic
        const to = later ? i + 1 : i - 1;
        if (to < 0 || to >= state.sort.length) return;
        addSort(main.dataset.key, to);
    });

    /* ---------- drag and drop between the sort zones ---------- */
    let drag = null;
    const clearDrag = () => root.querySelectorAll('.is-dragging, .is-over').forEach((el) => el.classList.remove('is-dragging', 'is-over'));
    root.addEventListener('dragstart', (e) => {
        const c = e.target.closest?.('.ad-chip');
        if (!c) return;
        drag = { key: c.dataset.key, from: c.dataset.zone };
        e.dataTransfer.effectAllowed = 'move';
        e.dataTransfer.setData('text/plain', c.dataset.key);
        c.classList.add('is-dragging');
    });
    root.addEventListener('dragend', () => { drag = null; clearDrag(); });
    root.addEventListener('dragover', (e) => {
        const zone = drag && e.target.closest?.('.ad-zone');
        if (!zone) return;
        e.preventDefault();
        e.dataTransfer.dropEffect = 'move';
        root.querySelectorAll('.ad-zone.is-over').forEach((z) => { if (z !== zone) z.classList.remove('is-over'); });
        zone.classList.add('is-over');
    });
    root.addEventListener('dragleave', (e) => {
        const zone = e.target.closest?.('.ad-zone');
        if (zone && !zone.contains(e.relatedTarget)) zone.classList.remove('is-over');
    });
    root.addEventListener('drop', (e) => {
        const zone = drag && e.target.closest?.('.ad-zone');
        if (!zone) return;
        e.preventDefault();
        const { key, from } = drag;
        drag = null;
        clearDrag();
        if (zone.dataset.zone === 'available') { if (from === 'active') removeSort(key); return; }
        // Insert before the first card the pointer is ahead of (reading order: right-to-left in Arabic).
        const chips = [...zone.querySelectorAll('.ad-chip')].filter((c) => c.dataset.key !== key);
        let index = chips.length;
        for (let i = 0; i < chips.length; i += 1) {
            const r = chips[i].getBoundingClientRect();
            const sameLine = e.clientY >= r.top && e.clientY <= r.bottom;
            const ahead = DIR === 'rtl' ? e.clientX > r.left + r.width / 2 : e.clientX < r.left + r.width / 2;
            if ((sameLine && ahead) || e.clientY < r.top) { index = i; break; }
        }
        addSort(key, index);
    });

    async function exportExcel(btn) {
        const label = btn.querySelector('span');
        btn.disabled = true;
        label.textContent = A.exporting;
        try {
            const res = await fetch(`/api/admin/applications/export?${queryString()}&lang=${LANG}`, { credentials: 'same-origin', headers: { 'X-Requested-With': 'fetch' } });
            if (res.status === 401) { signedOut(); return; }
            if (!res.ok) throw new Error(`HTTP ${res.status}`);
            const blob = await res.blob();
            const header = res.headers.get('Content-Disposition') || '';
            const name = decodeURIComponent((/filename\*=UTF-8''([^;]+)/i.exec(header) || /filename="?([^";]+)"?/i.exec(header) || [])[1] || 'applications.xlsx');
            const url = URL.createObjectURL(blob);
            const a = document.createElement('a');
            a.href = url;
            a.download = name;
            document.body.append(a);
            a.click();
            a.remove();
            setTimeout(() => URL.revokeObjectURL(url), 2000);
        } catch {
            announce(A.exportFailed);
            const info = root.querySelector('.ad-info');
            if (info) info.innerHTML = `<span class="ad-error-text">${esc(A.exportFailed)}</span>`;
        } finally {
            btn.disabled = false;
            label.textContent = A.export;
        }
    }

    window.addEventListener('hashchange', onRoute);
    // New applications show up in the bell without reloading.
    setInterval(() => { if (!document.hidden) loadNotif(); }, 60000);
    document.addEventListener('visibilitychange', () => { if (!document.hidden) loadNotif(); });

    /* ---------- boot ---------- */
    async function boot() {
        try {
            state.me = await api('GET', '/api/admin/auth/me');
        } catch (err) {
            if (err.status === 401) { renderSignIn(); return; }
            root.innerHTML = `
                <div class="ad-login"><div class="ad-login-box"><div class="ad-login-card" role="alert">
                    <p>${esc(A.serverDown)}</p>
                    <button type="button" class="ad-btn ad-btn--primary" data-act="retry">${esc(A.retry)}</button>
                </div></div></div>`;
            return;
        }
        start();
    }
    boot();
})();
