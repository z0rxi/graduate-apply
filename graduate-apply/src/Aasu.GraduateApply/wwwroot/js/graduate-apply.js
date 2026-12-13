/* =====================================================================
 * AASU Graduate Programs Application Portal — Academic Year 2027/2028
 * Used by: index.html (AR, RTL) · en.html (EN, LTR) — standalone portal folder
 * Pure Vanilla JS, no dependencies. Renders into #ga-portal.
 * Language: document.documentElement.lang → 'ar' | 'en'
 *
 * Talks to the ASP.NET back end (Aasu.GraduateApply) through /api — see section 5.
 * Accounts, drafts, uploaded files and decisions are kept on the server; the browser
 * only keeps the theme choice. Sign-in uses an HttpOnly cookie set by the server.
 * Document reading (OCR) is still a demo on the server: it returns sample values,
 * and the portal says so.
 * ===================================================================== */
/* ---------- Dark mode toggle (portal and admin pages) ----------
 * The <head> script sets html[data-theme] before paint; this wires the bar button and remembers the choice. */
(() => {
    const btn = document.querySelector('[data-theme-toggle]');
    if (!btn) return;
    const html = document.documentElement;
    const sync = () => btn.setAttribute('aria-pressed', String(html.dataset.theme === 'dark'));
    btn.addEventListener('click', () => {
        html.dataset.theme = html.dataset.theme === 'dark' ? 'light' : 'dark';
        try { localStorage.setItem('aasu-ga-theme', html.dataset.theme); } catch { /* private mode */ }
        sync();
    });
    sync();
})();

(() => {
    'use strict';

    const root = document.getElementById('ga-portal');   // null on admin.html, which only reads window.GA_SHARED

    const LANG = String(document.documentElement.lang || 'ar').toLowerCase().startsWith('en') ? 'en' : 'ar';
    const IS_EN = LANG === 'en';

    /* =================================================================
     * 1) CONFIG
     * ================================================================= */
    const CONFIG = {
        deadline: '2027-03-07',          // last day to submit (the server checks it again)
        langTestMinDate: '2025-03-07',   // test must be within 2 years of the deadline
        inquiriesEmail: 'masters.admissions@aasu.edu.kw',
        mimeTypes: ['application/pdf', 'image/jpeg', 'image/png'],
        acceptAttr: '.pdf,.jpg,.jpeg,.png',
        maxBytes: 10 * 1024 * 1024,      // same limit as the server
        trackRefreshMs: 60000,           // Track Order checks for a new stage or decision this often
    };

    // Admission criteria — "Admission Requirements for Graduate Programs" (identical for all five programs).
    const REQ = { seats: 15, minGpa: 3.0 };
    const TESTS = {
        toefl: { label: 'TOEFL iBT', min: 80, minLabel: '80', max: 120, step: 1 },
        ielts: { label: 'IELTS Academic', min: 6, minLabel: '6.0', max: 9, step: 0.5 },
    };
    // Extra score fields. GRE and "other" exams are accepted for manual review only (not in the official English requirement).
    const IELTS_BANDS = ['ieltsReading', 'ieltsListening', 'ieltsSpeaking', 'ieltsWriting'];
    const SCALES = {
        ieltsReading: { min: 0, max: 9, step: 0.5 }, ieltsListening: { min: 0, max: 9, step: 0.5 },
        ieltsSpeaking: { min: 0, max: 9, step: 0.5 }, ieltsWriting: { min: 0, max: 9, step: 0.5 },
        greVerbal: { min: 130, max: 170, step: 1 }, greQuant: { min: 130, max: 170, step: 1 }, greWriting: { min: 0, max: 6, step: 0.5 },
    };

    /* =================================================================
     * 2) PROGRAMS
     * ================================================================= */
    const COLLEGES = {
        eng: { ar: 'كلية الهندسة والطاقة', en: 'College of Engineering and Energy' },
        cse: { ar: 'كلية النظم وهندسة الحاسوب', en: 'College of Computer and Systems Engineering' },
        bus: { ar: 'كلية إدارة وريادة الأعمال', en: 'College of Business and Entrepreneurship' },
    };
    const CS_MAJORS = {
        en: 'Computer Science, Computer Engineering, Software Engineering, Information Technology, Information Systems, Data Science, Artificial Intelligence, and Cybersecurity.',
        ar: 'علوم الحاسوب، هندسة الحاسوب، هندسة البرمجيات، تقنية المعلومات، نظم المعلومات، علوم البيانات، الذكاء الاصطناعي، والأمن السيبراني.',
    };
    const PROGRAMS = [
        {
            id: 'energy', college: 'eng', accepted: ['bsc', 'beng'],
            name: { ar: 'هندسة أنظمة الطاقة', en: 'Energy Systems Engineering' },
            majors: {
                en: 'Electrical Engineering, Mechanical Engineering, Energy Engineering, Mechatronics Engineering, Renewable Energy Engineering, Chemical Engineering, and Electronics Engineering.',
                ar: 'الهندسة الكهربائية، الهندسة الميكانيكية، هندسة الطاقة، هندسة الميكاترونكس، هندسة الطاقة المتجددة، الهندسة الكيميائية، وهندسة الإلكترونيات.',
            },
            sampleMajor: { en: 'Electrical Engineering', ar: 'الهندسة الكهربائية' },
        },
        {
            id: 'biomedical', college: 'eng', accepted: ['bsc', 'beng'],
            name: { ar: 'الهندسة الطبية الحيوية', en: 'Biomedical Engineering' },
            majors: {
                en: 'Electrical Engineering, Mechanical Engineering, Mechatronics Engineering, Electronics Engineering, and Biomedical Engineering.',
                ar: 'الهندسة الكهربائية، الهندسة الميكانيكية، هندسة الميكاترونكس، هندسة الإلكترونيات، والهندسة الطبية الحيوية.',
            },
            sampleMajor: { en: 'Biomedical Engineering', ar: 'الهندسة الطبية الحيوية' },
        },
        {
            id: 'cyber', college: 'cse', accepted: ['bsc', 'beng'],
            name: { ar: 'هندسة الأمن السيبراني', en: 'Cybersecurity Engineering' },
            majors: CS_MAJORS,
            sampleMajor: { en: 'Computer Engineering', ar: 'هندسة الحاسوب' },
        },
        {
            id: 'dsai', college: 'cse', accepted: ['bsc', 'beng'],
            name: { ar: 'علوم البيانات والذكاء الاصطناعي', en: 'Data Science and Artificial Intelligence' },
            majors: CS_MAJORS,
            sampleMajor: { en: 'Computer Science', ar: 'علوم الحاسوب' },
        },
        {
            id: 'fintech', college: 'bus', accepted: ['bsc', 'beng', 'bbus'], business: true,
            name: { ar: 'التكنولوجيا المالية وإدارة المخاطر', en: 'FinTech and Risk Management' },
            majors: {
                en: 'Mathematics/Statistics, Computer Science, Engineering, Data Science, Cybersecurity, Artificial Intelligence, Finance, Economics, Business Administration, Marketing, Accounting, and Project Management.',
                ar: 'الرياضيات/الإحصاء، علوم الحاسوب، الهندسة، علوم البيانات، الأمن السيبراني، الذكاء الاصطناعي، التمويل، الاقتصاد، إدارة الأعمال، التسويق، المحاسبة، وإدارة المشاريع.',
            },
            sampleMajor: { en: 'Finance', ar: 'التمويل' },
        },
    ];

    // Degree Type options: Bachelor of Business appears ONLY for FinTech and Risk Management.
    const degreeOptions = (programId) => (programById(programId)?.business ? ['bsc', 'beng', 'bbus'] : ['bsc', 'beng']);

    /* =================================================================
     * 3) STRINGS (AR / EN)
     * ================================================================= */
    const I18N = {
        en: {
            portalTitle: 'Graduate Programs Application Portal 2027/2028',
            kicker: 'Abdullah Al Salem University · Graduate Admissions',
            indexTitle: 'Five master’s programs, full time or part time',
            deadline: 'Deadline: March 7, 2027',
            loading: 'Loading the portal…',
            signIn: 'Sign In',
            createAccount: 'Create Account',
            identifier: 'Civil ID or Email',
            password: 'Password',
            noAccount: "Don't have an account?",
            haveAccount: 'Already have an account?',
            signInError: 'The Civil ID/email or password is incorrect.',
            signupSteps: ['Civil ID', 'Email & Password', 'Verify Email'],
            ocrChip: 'AI OCR Scan',
            civilTitle: 'Upload your Civil ID',
            civilIntro: 'Upload a clear copy of your Civil ID. Your details will be read automatically — review and correct them before continuing.',
            dropTitle: 'Drag and drop your file here, or',
            browse: 'browse',
            dropFormats: 'PDF, JPG or PNG',
            scanningCivil: 'Scanning your Civil ID…',
            scanningTranscript: 'Scanning your document…',
            scanDone: 'Details extracted. Please review every field.',
            scanFailed: 'The document could not be read automatically. Please enter the details manually.',
            demoData: 'Demo mode: sample values are shown — replace them with your own details.',
            firstName: 'First Name',
            lastName: 'Last Name',
            birthday: 'Date of Birth',
            civilId: 'Civil ID No.',
            nationality: 'Nationality',
            confirmCivil: 'I confirm the Civil ID details are accurate',
            next: 'Next',
            back: 'Back',
            continue: 'Save & Continue',
            email: 'Email',
            confirmEmail: 'Confirm Email',
            passwordHint: 'At least 8 characters, including a letter and a number.',
            emailNotice: 'All official university communications and admission test invitations are sent exclusively by email. Please check your inbox regularly, including the Spam/Junk folders.',
            createBtn: 'Create Account',
            verifyTitle: 'Verify your email',
            verifyIntro: 'Enter the 6-digit verification code sent to',
            otpLabel: 'Verification Code',
            otpServerLog: 'Test environment: emails are not sent. The code is written to the server log.',
            verifyBtn: 'Verify & Continue',
            resendCode: 'Send a new code',
            codeResent: 'A new code has been sent to your email.',
            uploading: 'Uploading…',
            saveFailed: 'Not saved — check your connection. We will try again with your next change.',
            serverDown: 'The application portal is not available right now. Please try again in a few minutes.',
            retry: 'Try again',

            applicant: 'Applicant',
            portalNav: 'Portal navigation',
            menu: 'Menu',
            navApply: 'Apply',
            navTrack: 'Track Order',
            navLogout: 'Logout',
            applyTitle: 'Apply',
            trackTitle: 'Track Order',
            progressLabel: 'Application progress',
            savedAuto: 'Your progress is saved automatically as a draft.',
            savedAt: (t) => `Draft saved automatically · ${t}`,
            stepOf: (n) => `Step ${n} of 5`,
            steps: ['Required Documents', 'Program & Study Mode', 'Personal Information', 'Academic & Language', 'Review & Submit'],
            selectPlaceholder: 'Select…',

            programLegend: 'Select a program',
            msc: 'MSc',
            studyMode: 'Study Mode',
            gradStatus: 'Graduation Status',
            reqTitle: 'Program Requirements',
            reqEmpty: 'Select a program to view its admission requirements.',
            reqSeats: 'Seats',
            reqGpa: 'Minimum GPA',
            reqWeights: 'Admission Weights',
            reqWeightsVal: '60% GPA + 40% Admission Test',
            reqPass: 'Admission test passing score: 60%',
            reqLang: 'English Language',
            reqLangVal: 'TOEFL iBT ≥ 80 or IELTS Academic ≥ 6.0',
            reqMajors: 'Eligible Majors',
            reqDegrees: 'Accepted Degrees',

            prefillNote: 'Pre-filled from your Civil ID and passport. Review the details and complete the remaining fields.',
            civilLocked: 'Linked to your account.',
            mobile: 'Mobile Number',
            gender: 'Gender',
            address: 'Address',
            passportNo: 'Valid Passport Number',
            passportExpiry: 'Passport Expiry Date',

            transcriptChip: 'AI OCR Transcript Scan',
            transcriptTitle: 'Upload your Official Transcript or Graduation Certificate',
            transcriptIntro: 'Your GPA and academic details will be read automatically. Review them before continuing.',
            gpa: 'Cumulative GPA (4.0 scale)',
            university: 'University Name',
            major: 'Major',
            gradYear: 'Graduation Year',
            gradDateExpected: 'Expected Graduation Date',
            gradDateHint: 'As stated on the “To Whom It May Concern” certificate from your university.',
            transcriptConfirm: 'I confirm the GPA and academic details match the uploaded document',
            degreeSection: 'Degree & Institution',
            degreeType: 'Degree Type',
            institution: 'Institution Location / Type',
            equivHint: {
                public: 'No equivalency certificate is required.',
                private: 'A PUC Equivalency Certificate is required. Upload it in Step 1 (Required Documents).',
                outside: 'A MOHE Equivalency Certificate is required. Upload it in Step 1 (Required Documents).',
            },
            langSection: 'English Language Proficiency',
            greSection: 'GRE General Test',
            otherSection: 'Other Exam',
            optionalTag: 'Optional',
            greToggle: 'Include my GRE General Test scores',
            otherToggle: 'Include another exam',
            optionalExamNote: 'Optional. Not part of the published admission requirements — Admissions may consider it alongside your application. Upload its official score report in Step 1.',
            greDate: 'GRE test date',
            otherDate: 'Test date',
            langTest: 'Test',
            langScore: 'Score',
            langDate: 'Test Date',
            langDateHint: 'Must be on or after March 7, 2025.',
            langScoreOverall: 'Overall band score',
            ieltsBands: 'IELTS band scores',
            bands: { reading: 'Reading', listening: 'Listening', speaking: 'Speaking', writing: 'Writing' },
            greVerbal: 'Verbal Reasoning',
            greQuant: 'Quantitative Reasoning',
            greWriting: 'Analytical Writing',
            greScores: 'GRE scores',
            otherName: 'Exam name',
            otherScore: 'Your score',
            otherMin: 'Minimum required score',
            otherMax: 'Total (maximum) score',
            otherMinHint: 'The minimum set by the exam or the program you are applying to.',
            rangeHint: (min, max) => `${min}–${max}`,
            ieltsMismatch: (x) => `Your band scores average to ${x}. Check your overall score.`,
            otherOk: (score, max) => `Meets the minimum you entered (${score} / ${max}).`,
            otherBelow: (min) => `Below the minimum you entered (${min}).`,
            dateValid: 'Valid date.',
            gpaOk: 'Meets the minimum GPA of 3.0 / 4.0.',
            gpaLow: 'Below the minimum GPA of 3.0 / 4.0. AASU reserves the right to recalculate your GPA according to university regulations.',
            scoreOk: (test, min) => `Meets the minimum score (${test} ≥ ${min}).`,
            dateOk: 'Valid — taken within two years of the application deadline.',

            docsIntro: 'Start with your documents. Your transcript, passport and language report are read automatically to fill in Steps 3 and 4. Upload clear, legible copies in PDF, JPG or PNG format; incomplete applications or unclear documents will be rejected.',
            optional: 'Optional',
            ifApplicable: 'If applicable',
            reading: 'Reading…',
            notProvided: 'Not provided (optional)',
            fills: (n) => `Fills Step ${n} automatically`,
            autoFilled: (n) => `Details read automatically — check them in Step ${n}.`,
            autoFailed: (n) => `Couldn’t be read automatically — enter the details in Step ${n}.`,
            prefillAcademic: 'Filled in from your transcript and language report. Check every value before continuing.',
            authHeading: 'Access your application',
            authLead: 'Sign in to continue, or create an account to start applying.',
            decision: { accepted: 'Accepted', rejected: 'Not accepted' },
            decisionText: { accepted: 'Congratulations — you have been offered admission. Details will be sent to your email.', rejected: 'We are unable to offer you admission this year. Thank you for applying to AASU.' },
            required: 'Required',
            upload: 'Upload',
            replace: 'Replace',
            uploaded: 'Uploaded ✓',
            remove: 'Remove',
            notUploaded: 'Not uploaded',
            fileAdded: (name) => `${name} uploaded.`,
            docs: {
                transcript: 'Official Academic Transcripts',
                transcriptDesc: 'All final transcripts, including transcripts for transferred courses. Expected graduates: the most recent transcript.',
                addTranscript: 'Add transferred-course transcript',
                gradCert: "Graduation Certificate or 'To Whom It May Concern' Certificate",
                gradCertDesc: "Graduates: your graduation certificate. Expected graduates: an official 'To Whom It May Concern' certificate from your university confirming your expected graduation.",
                greReport: 'GRE Score Report',
                greReportDesc: 'Official GRE General Test score report. Only needed if you include GRE scores in Step 4.',
                otherReport: 'Other Exam Score Report',
                otherReportDesc: 'Official score report for any other exam you include in Step 4.',
                recommendation: 'Recommendation Letter',
                recommendationDesc: 'A letter from a professor or employer supporting your application. Not required, but it can strengthen your application.',
                civilId: 'Valid Civil ID',
                civilIdDesc: 'A clear copy of your valid Civil ID.',
                fromSignup: 'Added from your account sign-up',
                passport: 'Valid Passport (Personal Info Pages)',
                passportDesc: 'A copy of the personal data pages of a valid passport.',
                langReport: 'Language Proficiency Test Score Report',
                langReportDesc: 'Official TOEFL iBT or IELTS Academic score report.',
                mohe: 'MOHE Equivalency Certificate',
                moheDesc: 'Issued by the Ministry of Higher Education — required for graduates of universities outside Kuwait.',
                puc: 'PUC Equivalency Certificate',
                pucDesc: 'Issued by the Private Universities Council — required for graduates of private universities in Kuwait.',
            },

            reviewIntro: 'Review your application carefully. It cannot be edited after submission.',
            edit: 'Edit',
            declTitle: 'Declarations',
            decl: [
                'I declare that all information provided is accurate and that all uploaded documents are clear and legible. I understand that incomplete applications, or applications containing inaccurate information or unclear attachments, will be rejected.',
                "I understand that meeting the application requirements does not guarantee admission; selection depends on each program's capacity and the admission test criteria.",
                'I understand that an invitation to the admission test does not confirm final eligibility, and that absence from the admission test will cancel my application.',
                'I understand that all communication with the university is conducted exclusively by email, and that I am responsible for checking my inbox regularly, including the Spam/Junk folders.',
            ],
            submit: 'Submit Application',
            submitting: 'Submitting…',
            submittedAnnounce: (ref) => `Application submitted. Reference ID ${ref}.`,
            lockedTitle: 'Application submitted',
            lockedText: 'Your application has been submitted and locked for editing. Reference ID:',
            goTrack: 'Track Order',

            noApp: 'You have not submitted an application yet.',
            startApp: 'Go to Application',
            refId: 'Reference ID',
            program: 'Program',
            submittedOn: 'Submission Date',
            status: 'Status',
            timelineTitle: 'Application Status',
            stages: [
                { t: 'Submitted', d: 'Application received' },
                { t: 'Under Review', d: 'Document verification and GPA calculation' },
                { t: 'Admission Test', d: 'Check your email for the invitation' },
                { t: 'Final Evaluation', d: '60% GPA + 40% admission test' },
                { t: 'Final Decision', d: 'Sent to you by email' },
            ],
            inquiries: 'For official inquiries, please contact',
            wf: {
                reason: 'Reason (optional)',
                extraTranscript: 'Transferred-course transcript',
                correction: {
                    title: 'Corrections requested', due: (d) => `Please respond by ${d}.`, upload: 'Upload a new file', again: 'Replace the file again',
                    replaced: 'New file uploaded', saveFields: 'Save the corrected values', resubmit: 'Send my corrections',
                },
                interview: {
                    title: 'Your interview', when: 'Date and time', how: 'Format', location: 'Location', link: 'Meeting link',
                    mode: { Online: 'Online', InPerson: 'In person' }, minutes: (n) => `${n} minutes`,
                    confirm: 'Confirm that I will attend', confirmed: 'You confirmed your attendance.',
                },
                offer: {
                    title: 'Admission decision',
                    outcome: { Accepted: 'You have been offered admission', ConditionallyAccepted: 'You have been offered conditional admission', Waitlisted: 'You are on the waitlist', Rejected: 'Admission decision' },
                    answerBy: (d) => `Please answer the offer by ${d}.`,
                    status: { Accepted: 'You accepted the offer.', Declined: 'You declined the offer.', Expired: 'The offer has expired.', Withdrawn: 'The offer was withdrawn.' },
                    accept: 'Accept the offer', decline: 'Decline the offer',
                    declineText: 'Declining gives your seat to another applicant and cannot be undone.',
                    conditionsFirst: 'Meet the conditions below before you can accept the offer.',
                },
                conditions: {
                    title: 'Conditions of your admission', due: (d) => `Due ${d}`, feedback: 'Admissions feedback',
                    file: 'Supporting document (PDF, JPG or PNG)', note: 'Note (optional)', send: 'Send to Admissions',
                    status: { Pending: 'Waiting for your evidence', Submitted: 'Sent, awaiting review', UnderReview: 'Under review', Satisfied: 'Met', Rejected: 'Not accepted — please send it again', Expired: 'Expired', Waived: 'Waived' },
                },
                messages: {
                    title: 'Messages with Admissions', from: { admissions: 'Admissions', applicant: 'You' }, none: 'No messages yet.',
                    label: 'Write to Admissions', send: 'Send message',
                },
                withdraw: {
                    link: 'Withdraw my application', button: 'Withdraw the application',
                    text: 'Withdrawing ends your application for this admission cycle. It cannot be undone.',
                },
                done: {
                    resubmit: 'Your corrections were sent to Admissions.', editCorrections: 'The corrected values were saved.',
                    confirmInterview: 'Thank you — your attendance is confirmed.', acceptOffer: 'You accepted the offer. Welcome to AASU!',
                    declineOffer: 'You declined the offer.', withdraw: 'Your application was withdrawn.', submitConditionEvidence: 'Your evidence was sent.',
                    sendMessage: 'Your message was sent.', upload: (t) => `New file uploaded: ${t}.`,
                },
                err: {
                    load: 'The latest status of your application could not be loaded. Please refresh the page.',
                    generic: 'The request could not be completed. Please try again.',
                    staleVersion: 'Your application changed meanwhile and has been reloaded. Please check it and try again.',
                    correctionIncomplete: 'Please upload a new file for:', incomplete: 'Please check these values:',
                    correctionExpired: 'The deadline for corrections has passed. Admissions will contact you.',
                    offerExpired: 'The offer has expired.', conditionsPending: 'Meet the mandatory conditions first.',
                    invalidStatus: 'This is no longer possible at the current stage of your application.', invalidTransition: 'This is no longer possible at the current stage of your application.',
                    requestInProgress: 'This request is already being processed.', fieldsLocked: 'Only the values Admissions asked for can be changed.',
                    documentLocked: 'Only the documents Admissions asked for can be replaced.', evidenceRequired: 'Attach a file or write a note.',
                    tooMany: 'Too many requests. Wait a minute and try again.',
                },
            },

            opts: {
                studyMode: { full: 'Full-time', part: 'Part-time' },
                gradStatus: { graduated: 'Graduated', expected: 'Expected Graduate' },
                gender: { male: 'Male', female: 'Female' },
                institution: { public: 'Public University in Kuwait', private: 'Private University in Kuwait', outside: 'University Outside Kuwait' },
                degree: { bsc: 'Bachelor of Science (BSc)', beng: 'Bachelor of Engineering (BEng)', bbus: 'Bachelor of Business' },
                langTest: { toefl: 'TOEFL iBT', ielts: 'IELTS Academic' },
            },

            err: {
                required: 'This field is required.',
                choose: 'Please select an option.',
                civilFile: 'Please upload your Civil ID.',
                civilIdFormat: 'The Civil ID number must be 12 digits.',
                civilExists: 'An account with this Civil ID already exists. Please sign in.',
                confirm: 'Please confirm to continue.',
                dateInvalid: 'Enter a valid date.',
                birthFuture: 'Date of birth must be in the past.',
                emailFormat: 'Enter a valid email address.',
                emailMatch: 'The email addresses do not match.',
                emailExists: 'This email is already registered to another account.',
                passwordRule: 'Password must be at least 8 characters and include a letter and a number.',
                otpFormat: 'Enter the 6-digit code.',
                otpInvalid: 'The verification code is incorrect.',
                fileType: 'Only PDF, JPG or PNG files are accepted.',
                mobile: 'Enter a valid mobile number (8–15 digits).',
                passportNo: 'Enter a valid passport number (6–12 letters or digits).',
                passportExpired: 'Your passport must be valid (expiry date after today).',
                gpaFormat: 'Enter a GPA between 0.00 and 4.00.',
                year: 'Enter a valid 4-digit year.',
                gradDatePast: 'The expected graduation date cannot be in the past.',
                transcriptFile: 'Please upload your official transcript or graduation certificate.',
                transcriptConfirm: 'Please confirm the GPA and academic details match the uploaded document.',
                scoreRange: (max) => `Enter a valid score between 0 and ${max}.`,
                ieltsStep: 'IELTS scores are reported in steps of 0.5.',
                halfStep: 'This score is reported in steps of 0.5.',
                rangeBetween: (min, max) => `Enter a score between ${min} and ${max}.`,
                number: 'Enter a number.',
                totalInvalid: 'Enter a total score greater than 0.',
                minAboveTotal: 'The minimum can’t be higher than the total score.',
                scoreMin: (test, min) => `Below the minimum required score (${test} ${min}).`,
                testDateOld: 'The test must have been taken on or after March 7, 2025 (within two years of the application deadline).',
                testDateFuture: 'The test date cannot be in the future.',
                docMissing: 'This document is required.',
                examDocMissing: { gre: 'Upload the GRE score report in Step 1 (Required Documents), or untick this option.', other: 'Upload the score report for this exam in Step 1 (Required Documents), or untick this option.' },
                equivMissing: { private: 'Upload the PUC Equivalency Certificate in Step 1 (Required Documents).', outside: 'Upload the MOHE Equivalency Certificate in Step 1 (Required Documents).' },
                declarations: 'Please accept all declarations to submit your application.',
                deadlinePassed: 'The application period has closed (deadline: March 7, 2027).',
                fixStep: (n) => `Please complete Step ${n} before submitting.`,
                submitFailed: 'The application could not be submitted. Please try again.',
                otpExpired: 'This code has expired or was entered wrongly too many times. Send a new code.',
                locked: 'Too many unsuccessful attempts. Please wait 15 minutes and try again.',
                tooMany: 'Too many requests. Please wait a minute and try again.',
                tooSoon: 'Please wait a minute before asking for another code.',
                emailFailed: 'We could not send the verification email. Use “Send a new code” to try again.',
                fileTooLarge: 'The file is larger than 10 MB.',
                uploadFailed: 'The file could not be uploaded. Please try again.',
                network: 'We could not reach the server. Check your connection and try again.',
                sessionExpired: 'Your session has ended. Please sign in again.',
            },
        },

        ar: {
            portalTitle: 'بوابة التقديم لبرامج الماجستير 2027/2028',
            kicker: 'جامعة عبدالله السالم · القبول في الدراسات العليا',
            indexTitle: 'خمسة برامج ماجستير، بدوام كامل أو جزئي',
            deadline: 'آخر موعد للتقديم: 7 مارس 2027',
            loading: 'جارٍ تحميل البوابة…',
            signIn: 'تسجيل الدخول',
            createAccount: 'إنشاء حساب',
            identifier: 'الرقم المدني أو البريد الإلكتروني',
            password: 'كلمة المرور',
            noAccount: 'ليس لديك حساب؟',
            haveAccount: 'لديك حساب بالفعل؟',
            signInError: 'الرقم المدني/البريد الإلكتروني أو كلمة المرور غير صحيحة.',
            signupSteps: ['البطاقة المدنية', 'البريد الإلكتروني وكلمة المرور', 'تأكيد البريد الإلكتروني'],
            ocrChip: 'مسح ذكي (AI OCR)',
            civilTitle: 'ارفع البطاقة المدنية',
            civilIntro: 'ارفع نسخة واضحة من البطاقة المدنية، وستُستخرج بياناتك تلقائيًا. يُرجى مراجعتها وتصحيحها قبل المتابعة.',
            dropTitle: 'اسحب الملف وأفلته هنا، أو',
            browse: 'تصفّح',
            dropFormats: 'PDF أو JPG أو PNG',
            scanningCivil: 'جارٍ مسح البطاقة المدنية…',
            scanningTranscript: 'جارٍ مسح المستند…',
            scanDone: 'تم استخراج البيانات. يُرجى مراجعة جميع الحقول.',
            scanFailed: 'تعذّرت قراءة المستند تلقائيًا. يُرجى إدخال البيانات يدويًا.',
            demoData: 'وضع تجريبي: القيم المعروضة نموذجية — استبدلها ببياناتك الفعلية.',
            firstName: 'الاسم الأول',
            lastName: 'اسم العائلة',
            birthday: 'تاريخ الميلاد',
            civilId: 'الرقم المدني',
            nationality: 'الجنسية',
            confirmCivil: 'أقرّ بصحة بيانات البطاقة المدنية',
            next: 'التالي',
            back: 'السابق',
            continue: 'حفظ ومتابعة',
            email: 'البريد الإلكتروني',
            confirmEmail: 'تأكيد البريد الإلكتروني',
            passwordHint: '8 أحرف على الأقل، وتتضمن حرفًا ورقمًا.',
            emailNotice: 'تُرسَل جميع المراسلات الرسمية للجامعة ودعوات اختبار القبول عبر البريد الإلكتروني حصريًا. يُرجى متابعة بريدك بانتظام، بما في ذلك مجلد الرسائل غير المرغوب فيها (Spam/Junk).',
            createBtn: 'إنشاء الحساب',
            verifyTitle: 'تأكيد البريد الإلكتروني',
            verifyIntro: 'أدخل رمز التحقق المكوّن من 6 أرقام المُرسَل إلى',
            otpLabel: 'رمز التحقق',
            otpServerLog: 'بيئة اختبار: لا تُرسل رسائل البريد الإلكتروني، ويُكتب الرمز في سجل الخادم.',
            resendCode: 'إرسال رمز جديد',
            codeResent: 'أُرسل رمز جديد إلى بريدك الإلكتروني.',
            uploading: 'جارٍ الرفع…',
            saveFailed: 'لم يُحفظ — تحقق من اتصالك. سنعيد المحاولة مع التعديل التالي.',
            serverDown: 'بوابة التقديم غير متاحة حاليًا. يُرجى المحاولة بعد بضع دقائق.',
            retry: 'إعادة المحاولة',
            verifyBtn: 'تحقّق وتابِع',

            applicant: 'بيانات المتقدم',
            portalNav: 'قائمة البوابة',
            menu: 'القائمة',
            navApply: 'تقديم طلب',
            navTrack: 'تتبع الطلب',
            navLogout: 'تسجيل الخروج',
            applyTitle: 'تقديم طلب',
            trackTitle: 'تتبع الطلب',
            progressLabel: 'مراحل الطلب',
            savedAuto: 'يُحفظ تقدّمك تلقائيًا كمسودة.',
            savedAt: (t) => `تم حفظ المسودة تلقائيًا · ${t}`,
            stepOf: (n) => `الخطوة ${n} من 5`,
            steps: ['المستندات المطلوبة', 'البرنامج ونظام الدراسة', 'البيانات الشخصية', 'البيانات الأكاديمية واللغة', 'المراجعة والتقديم'],
            selectPlaceholder: 'اختر…',

            programLegend: 'اختر البرنامج',
            msc: 'ماجستير',
            studyMode: 'نظام الدراسة',
            gradStatus: 'حالة التخرج',
            reqTitle: 'متطلبات البرنامج',
            reqEmpty: 'اختر برنامجًا لعرض متطلبات القبول الخاصة به.',
            reqSeats: 'عدد المقاعد',
            reqGpa: 'الحد الأدنى للمعدل',
            reqWeights: 'أوزان القبول',
            reqWeightsVal: '60% المعدل + 40% اختبار القبول',
            reqPass: 'درجة النجاح في اختبار القبول: 60%',
            reqLang: 'اللغة الإنجليزية',
            reqLangVal: 'TOEFL iBT ≥ 80 أو IELTS Academic ≥ 6.0',
            reqMajors: 'التخصصات المؤهلة للتقديم',
            reqDegrees: 'الدرجات المقبولة',

            prefillNote: 'تمت تعبئة البيانات من البطاقة المدنية وجواز السفر. يُرجى مراجعتها واستكمال الحقول المتبقية.',
            civilLocked: 'مرتبط بحسابك.',
            mobile: 'رقم الهاتف',
            gender: 'الجنس',
            address: 'العنوان',
            passportNo: 'رقم جواز السفر الساري',
            passportExpiry: 'تاريخ انتهاء جواز السفر',

            transcriptChip: 'مسح ذكي لكشف الدرجات (AI OCR)',
            transcriptTitle: 'ارفع كشف الدرجات الرسمي أو شهادة التخرج',
            transcriptIntro: 'سيُستخرج المعدل والبيانات الأكاديمية تلقائيًا. يُرجى مراجعتها قبل المتابعة.',
            gpa: 'المعدل التراكمي (من 4.0)',
            university: 'اسم الجامعة',
            major: 'التخصص',
            gradYear: 'سنة التخرج',
            gradDateExpected: 'تاريخ التخرج المتوقع',
            gradDateHint: 'كما هو مذكور في شهادة «إلى من يهمه الأمر» الصادرة من جامعتك.',
            transcriptConfirm: 'أؤكد مطابقة المعدل والبيانات للمستند المرفق',
            degreeSection: 'الدرجة العلمية والجامعة',
            degreeType: 'نوع الدرجة',
            institution: 'موقع / نوع الجامعة',
            equivHint: {
                public: 'لا تُطلب شهادة معادلة.',
                private: 'تُطلب شهادة معادلة من مجلس الجامعات الخاصة (PUC). ارفعها في الخطوة 1 (المستندات المطلوبة).',
                outside: 'تُطلب شهادة معادلة من وزارة التعليم العالي (MOHE). ارفعها في الخطوة 1 (المستندات المطلوبة).',
            },
            langSection: 'إتقان اللغة الإنجليزية',
            greSection: 'اختبار GRE العام',
            otherSection: 'اختبار آخر',
            optionalTag: 'اختياري',
            greToggle: 'أرغب في إضافة درجات اختبار GRE العام',
            otherToggle: 'أرغب في إضافة اختبار آخر',
            optionalExamNote: 'اختياري. ليس من شروط القبول المعلنة — قد تأخذه إدارة القبول في الاعتبار مع طلبك. ارفع تقرير النتيجة الرسمي في الخطوة 1.',
            greDate: 'تاريخ اختبار GRE',
            otherDate: 'تاريخ الاختبار',
            langTest: 'الاختبار',
            langScore: 'الدرجة',
            langDate: 'تاريخ الاختبار',
            langDateHint: 'يجب أن يكون في 7 مارس 2025 أو بعده.',
            langScoreOverall: 'الدرجة الكلية (Overall)',
            ieltsBands: 'درجات مهارات IELTS',
            bands: { reading: 'القراءة', listening: 'الاستماع', speaking: 'التحدث', writing: 'الكتابة' },
            greVerbal: 'الاستدلال اللفظي (Verbal)',
            greQuant: 'الاستدلال الكمي (Quantitative)',
            greWriting: 'الكتابة التحليلية (Analytical Writing)',
            greScores: 'درجات GRE',
            otherName: 'اسم الاختبار',
            otherScore: 'درجتك',
            otherMin: 'الحد الأدنى المطلوب',
            otherMax: 'الدرجة الكلية (القصوى)',
            otherMinHint: 'الحد الأدنى الذي يحدده الاختبار أو البرنامج الذي تتقدم إليه.',
            rangeHint: (min, max) => `${min}–${max}`,
            ieltsMismatch: (x) => `متوسط درجات المهارات ${x}. تحقق من الدرجة الكلية.`,
            otherOk: (score, max) => `يستوفي الحد الأدنى الذي أدخلته (${score} / ${max}).`,
            otherBelow: (min) => `أقل من الحد الأدنى الذي أدخلته (${min}).`,
            dateValid: 'تاريخ صالح.',
            gpaOk: 'يستوفي الحد الأدنى للمعدل 3.0 / 4.0.',
            gpaLow: 'المعدل أقل من الحد الأدنى 3.0 / 4.0. تحتفظ الجامعة بحق إعادة احتساب المعدل وفق لوائحها.',
            scoreOk: (test, min) => `يستوفي الحد الأدنى (${test} ≥ ${min}).`,
            dateOk: 'صالح — أُجري الاختبار خلال سنتين من آخر موعد للتقديم.',

            docsIntro: 'ابدأ برفع مستنداتك. تُقرأ بيانات كشف الدرجات وجواز السفر وتقرير اختبار اللغة تلقائيًا لتعبئة الخطوتين 3 و4. ارفع نسخًا واضحة ومقروءة بصيغة PDF أو JPG أو PNG؛ يُرفض الطلب غير المكتمل أو الذي يحتوي على مرفقات غير واضحة.',
            optional: 'اختياري',
            ifApplicable: 'عند الانطباق',
            reading: 'جارٍ القراءة…',
            notProvided: 'لم يُرفق (اختياري)',
            fills: (n) => `يعبّئ الخطوة ${n} تلقائيًا`,
            autoFilled: (n) => `قُرئت البيانات تلقائيًا — راجعها في الخطوة ${n}.`,
            autoFailed: (n) => `تعذّرت القراءة التلقائية — أدخل البيانات في الخطوة ${n}.`,
            prefillAcademic: 'عُبّئت هذه البيانات من كشف الدرجات وتقرير اختبار اللغة. راجع كل قيمة قبل المتابعة.',
            authHeading: 'الدخول إلى طلبك',
            authLead: 'سجّل الدخول للمتابعة، أو أنشئ حسابًا لبدء التقديم.',
            decision: { accepted: 'مقبول', rejected: 'غير مقبول' },
            decisionText: { accepted: 'تهانينا — تم قبولك. ستصلك التفاصيل عبر بريدك الإلكتروني.', rejected: 'نعتذر عن عدم إمكانية قبولك هذا العام. نشكرك على التقديم إلى جامعة عبدالله السالم.' },
            required: 'مطلوب',
            upload: 'رفع',
            replace: 'استبدال',
            uploaded: 'تم الرفع ✓',
            remove: 'إزالة',
            notUploaded: 'غير مرفق',
            fileAdded: (name) => `تم رفع ${name}.`,
            docs: {
                transcript: 'كشوف الدرجات الأكاديمية الرسمية',
                transcriptDesc: 'جميع كشوف الدرجات النهائية، بما فيها كشوف المقررات المعادلة. للمتوقع تخرجهم: أحدث كشف درجات.',
                addTranscript: 'إضافة كشف مقررات معادلة',
                gradCert: 'شهادة التخرج أو شهادة «إلى من يهمه الأمر»',
                gradCertDesc: 'للخريجين: شهادة التخرج. للمتوقع تخرجهم: شهادة «إلى من يهمه الأمر» رسمية من جامعتك تفيد بتخرجك المتوقع.',
                greReport: 'تقرير نتيجة اختبار GRE',
                greReportDesc: 'تقرير النتيجة الرسمي لاختبار GRE العام. مطلوب فقط إذا أضفت درجات GRE في الخطوة 4.',
                otherReport: 'تقرير نتيجة الاختبار الآخر',
                otherReportDesc: 'تقرير النتيجة الرسمي لأي اختبار آخر تضيفه في الخطوة 4.',
                recommendation: 'خطاب توصية',
                recommendationDesc: 'خطاب من أستاذ جامعي أو جهة عمل يدعم طلبك. غير إلزامي، لكنه قد يعزز طلبك.',
                civilId: 'البطاقة المدنية السارية',
                civilIdDesc: 'نسخة واضحة من البطاقة المدنية السارية.',
                fromSignup: 'أُضيفت عند إنشاء الحساب',
                passport: 'جواز السفر الساري (صفحات البيانات الشخصية)',
                passportDesc: 'نسخة من صفحات البيانات الشخصية لجواز سفر ساري المفعول.',
                langReport: 'تقرير نتيجة اختبار اللغة',
                langReportDesc: 'تقرير النتيجة الرسمي لاختبار TOEFL iBT أو IELTS Academic.',
                mohe: 'شهادة المعادلة من وزارة التعليم العالي (MOHE)',
                moheDesc: 'مطلوبة لخريجي الجامعات خارج الكويت.',
                puc: 'شهادة المعادلة من مجلس الجامعات الخاصة (PUC)',
                pucDesc: 'مطلوبة لخريجي الجامعات الخاصة في الكويت.',
            },

            reviewIntro: 'راجع طلبك بعناية؛ لا يمكن تعديله بعد التقديم.',
            edit: 'تعديل',
            declTitle: 'الإقرارات',
            decl: [
                'أقرّ بصحة جميع البيانات المقدّمة ووضوح جميع المستندات المرفقة، وأعلم أن الطلب غير المكتمل أو الذي يحتوي على بيانات غير صحيحة أو مرفقات غير واضحة سيُرفض.',
                'أعلم أن استيفاء شروط التقديم لا يضمن القبول في البرنامج، وأن الاختيار يتم وفق الطاقة الاستيعابية لكل برنامج ومعايير اختبار القبول.',
                'أعلم أن دعوتي لاختبار القبول لا تعني استيفائي النهائي لشروط التقديم، وأن تغيّبي عن الاختبار يُلغي طلبي.',
                'أعلم أن التواصل مع الجامعة يتم حصريًا عبر البريد الإلكتروني، وأنني مسؤول عن متابعة بريدي بانتظام، بما في ذلك مجلد الرسائل غير المرغوب فيها (Spam/Junk).',
            ],
            submit: 'تقديم الطلب',
            submitting: 'جارٍ التقديم…',
            submittedAnnounce: (ref) => `تم تقديم الطلب. الرقم المرجعي ${ref}.`,
            lockedTitle: 'تم تقديم الطلب',
            lockedText: 'تم تقديم طلبك وإغلاقه أمام التعديل. الرقم المرجعي:',
            goTrack: 'تتبع الطلب',

            noApp: 'لم تقدّم طلبًا بعد.',
            startApp: 'الانتقال إلى الطلب',
            refId: 'الرقم المرجعي',
            program: 'البرنامج',
            submittedOn: 'تاريخ التقديم',
            status: 'الحالة',
            timelineTitle: 'حالة الطلب',
            stages: [
                { t: 'تم استلام الطلب' },
                { t: 'قيد تدقيق المستندات واحتساب المعدل' },
                { t: 'اختبار القبول — راجع بريدك الإلكتروني' },
                { t: 'التقييم النهائي: 60% معدل + 40% اختبار' },
                { t: 'القرار النهائي عبر البريد الإلكتروني' },
            ],
            inquiries: 'للاستفسارات الرسمية، يُرجى التواصل عبر',
            wf: {
                reason: 'السبب (اختياري)',
                extraTranscript: 'كشف درجات مقررات معادلة',
                correction: {
                    title: 'مطلوب تصحيحات', due: (d) => `يُرجى الرد قبل ${d}.`, upload: 'رفع ملف جديد', again: 'استبدال الملف مرة أخرى',
                    replaced: 'تم رفع ملف جديد', saveFields: 'حفظ القيم المصححة', resubmit: 'إرسال التصحيحات',
                },
                interview: {
                    title: 'المقابلة', when: 'التاريخ والوقت', how: 'طريقة المقابلة', location: 'المكان', link: 'رابط الاجتماع',
                    mode: { Online: 'عن بُعد', InPerson: 'حضوري' }, minutes: (n) => `${n} دقيقة`,
                    confirm: 'تأكيد الحضور', confirmed: 'أكدت حضورك.',
                },
                offer: {
                    title: 'قرار القبول',
                    outcome: { Accepted: 'تم قبولك', ConditionallyAccepted: 'تم قبولك قبولًا مشروطًا', Waitlisted: 'طلبك في قائمة الانتظار', Rejected: 'قرار القبول' },
                    answerBy: (d) => `يُرجى الرد على العرض قبل ${d}.`,
                    status: { Accepted: 'قبلت العرض.', Declined: 'رفضت العرض.', Expired: 'انتهت مهلة العرض.', Withdrawn: 'سُحب العرض.' },
                    accept: 'قبول العرض', decline: 'رفض العرض',
                    declineText: 'رفض العرض يمنح مقعدك لمتقدم آخر ولا يمكن التراجع عنه.',
                    conditionsFirst: 'يجب استيفاء الشروط أدناه قبل قبول العرض.',
                },
                conditions: {
                    title: 'شروط القبول', due: (d) => `المهلة ${d}`, feedback: 'ملاحظات القبول',
                    file: 'المستند الداعم (PDF أو JPG أو PNG)', note: 'ملاحظة (اختياري)', send: 'إرسال إلى القبول',
                    status: { Pending: 'بانتظار الإثبات', Submitted: 'أُرسل، بانتظار المراجعة', UnderReview: 'قيد المراجعة', Satisfied: 'مستوفى', Rejected: 'غير مقبول — يُرجى الإرسال مرة أخرى', Expired: 'منتهي', Waived: 'معفى' },
                },
                messages: {
                    title: 'الرسائل مع القبول', from: { admissions: 'القبول', applicant: 'أنت' }, none: 'لا توجد رسائل بعد.',
                    label: 'اكتب إلى القبول', send: 'إرسال الرسالة',
                },
                withdraw: {
                    link: 'سحب طلبي', button: 'سحب الطلب',
                    text: 'سحب الطلب ينهي طلبك في دورة القبول هذه ولا يمكن التراجع عنه.',
                },
                done: {
                    resubmit: 'أُرسلت تصحيحاتك إلى القبول.', editCorrections: 'حُفظت القيم المصححة.',
                    confirmInterview: 'شكرًا لك — تم تأكيد حضورك.', acceptOffer: 'قبلت العرض. مرحبًا بك في جامعة عبدالله السالم!',
                    declineOffer: 'رفضت العرض.', withdraw: 'سُحب طلبك.', submitConditionEvidence: 'أُرسل الإثبات.',
                    sendMessage: 'أُرسلت رسالتك.', upload: (t) => `تم رفع ملف جديد: ${t}.`,
                },
                err: {
                    load: 'تعذّر تحميل آخر حالة لطلبك. يُرجى تحديث الصفحة.',
                    generic: 'تعذّر إتمام الطلب. يُرجى المحاولة مرة أخرى.',
                    staleVersion: 'تغيّر طلبك في هذه الأثناء وأُعيد تحميله. يُرجى مراجعته والمحاولة مرة أخرى.',
                    correctionIncomplete: 'يُرجى رفع ملف جديد لـ:', incomplete: 'يُرجى مراجعة هذه القيم:',
                    correctionExpired: 'انتهت مهلة التصحيح. سيتواصل معك القبول.',
                    offerExpired: 'انتهت مهلة العرض.', conditionsPending: 'يجب استيفاء الشروط الإلزامية أولًا.',
                    invalidStatus: 'لم يعد هذا ممكنًا في المرحلة الحالية من طلبك.', invalidTransition: 'لم يعد هذا ممكنًا في المرحلة الحالية من طلبك.',
                    requestInProgress: 'هذا الطلب قيد التنفيذ بالفعل.', fieldsLocked: 'لا يمكن تغيير إلا القيم التي طلبها القبول.',
                    documentLocked: 'لا يمكن استبدال إلا المستندات التي طلبها القبول.', evidenceRequired: 'أرفق ملفًا أو اكتب ملاحظة.',
                    tooMany: 'طلبات كثيرة. انتظر دقيقة ثم حاول مرة أخرى.',
                },
            },

            opts: {
                studyMode: { full: 'دوام كامل', part: 'دوام جزئي' },
                gradStatus: { graduated: 'متخرج', expected: 'متوقع تخرجه' },
                gender: { male: 'ذكر', female: 'أنثى' },
                institution: { public: 'جامعة حكومية في الكويت', private: 'جامعة خاصة في الكويت', outside: 'جامعة خارج الكويت' },
                degree: { bsc: 'بكالوريوس العلوم (BSc)', beng: 'بكالوريوس الهندسة (BEng)', bbus: 'بكالوريوس الأعمال' },
                langTest: { toefl: 'TOEFL iBT', ielts: 'IELTS Academic' },
            },

            err: {
                required: 'هذا الحقل مطلوب.',
                choose: 'يُرجى اختيار أحد الخيارات.',
                civilFile: 'يُرجى رفع البطاقة المدنية.',
                civilIdFormat: 'يجب أن يتكوّن الرقم المدني من 12 رقمًا.',
                civilExists: 'يوجد حساب مسجّل بهذا الرقم المدني. يُرجى تسجيل الدخول.',
                confirm: 'يُرجى التأكيد للمتابعة.',
                dateInvalid: 'أدخل تاريخًا صحيحًا.',
                birthFuture: 'يجب أن يكون تاريخ الميلاد في الماضي.',
                emailFormat: 'أدخل بريدًا إلكترونيًا صحيحًا.',
                emailMatch: 'البريد الإلكتروني غير متطابق.',
                emailExists: 'هذا البريد الإلكتروني مسجّل لحساب آخر.',
                passwordRule: 'يجب أن تتكوّن كلمة المرور من 8 أحرف على الأقل وأن تتضمن حرفًا ورقمًا.',
                otpFormat: 'أدخل الرمز المكوّن من 6 أرقام.',
                otpInvalid: 'رمز التحقق غير صحيح.',
                fileType: 'تُقبل ملفات PDF أو JPG أو PNG فقط.',
                mobile: 'أدخل رقم هاتف صحيحًا (8–15 رقمًا).',
                passportNo: 'أدخل رقم جواز صحيحًا (6–12 حرفًا أو رقمًا).',
                passportExpired: 'يجب أن يكون جواز السفر ساري المفعول (تاريخ انتهاء بعد اليوم).',
                gpaFormat: 'أدخل معدلًا بين 0.00 و 4.00.',
                year: 'أدخل سنة صحيحة من 4 أرقام.',
                gradDatePast: 'لا يمكن أن يكون تاريخ التخرج المتوقع في الماضي.',
                transcriptFile: 'يُرجى رفع كشف الدرجات الرسمي أو شهادة التخرج.',
                transcriptConfirm: 'يُرجى تأكيد مطابقة المعدل والبيانات للمستند المرفق.',
                scoreRange: (max) => `أدخل درجة صحيحة بين 0 و ${max}.`,
                ieltsStep: 'تُحتسب درجات IELTS بزيادات 0.5.',
                halfStep: 'تُحتسب هذه الدرجة بزيادات 0.5.',
                rangeBetween: (min, max) => `أدخل درجة بين ${min} و ${max}.`,
                number: 'أدخل رقمًا.',
                totalInvalid: 'أدخل درجة كلية أكبر من 0.',
                minAboveTotal: 'لا يمكن أن يكون الحد الأدنى أعلى من الدرجة الكلية.',
                scoreMin: (test, min) => `الدرجة أقل من الحد الأدنى المطلوب (${test} ${min}).`,
                testDateOld: 'يجب أن يكون الاختبار قد أُجري في 7 مارس 2025 أو بعده (خلال سنتين من آخر موعد للتقديم).',
                testDateFuture: 'لا يمكن أن يكون تاريخ الاختبار في المستقبل.',
                docMissing: 'هذا المستند مطلوب.',
                examDocMissing: { gre: 'ارفع تقرير نتيجة GRE في الخطوة 1 (المستندات المطلوبة)، أو ألغِ هذا الخيار.', other: 'ارفع تقرير نتيجة هذا الاختبار في الخطوة 1 (المستندات المطلوبة)، أو ألغِ هذا الخيار.' },
                equivMissing: { private: 'ارفع شهادة معادلة مجلس الجامعات الخاصة (PUC) في الخطوة 1 (المستندات المطلوبة).', outside: 'ارفع شهادة معادلة وزارة التعليم العالي (MOHE) في الخطوة 1 (المستندات المطلوبة).' },
                declarations: 'يُرجى الموافقة على جميع الإقرارات لتقديم الطلب.',
                deadlinePassed: 'انتهت فترة التقديم (آخر موعد: 7 مارس 2027).',
                fixStep: (n) => `يُرجى استكمال الخطوة ${n} قبل التقديم.`,
                submitFailed: 'تعذّر تقديم الطلب. يُرجى المحاولة مرة أخرى.',
                otpExpired: 'انتهت صلاحية هذا الرمز أو أُدخل خطأً عدة مرات. اطلب رمزًا جديدًا.',
                locked: 'محاولات غير ناجحة كثيرة. يُرجى الانتظار 15 دقيقة ثم المحاولة مرة أخرى.',
                tooMany: 'طلبات كثيرة. يُرجى الانتظار دقيقة ثم المحاولة مرة أخرى.',
                tooSoon: 'يُرجى الانتظار دقيقة قبل طلب رمز آخر.',
                emailFailed: 'تعذّر إرسال رسالة التحقق. استخدم «إرسال رمز جديد» للمحاولة مرة أخرى.',
                fileTooLarge: 'حجم الملف أكبر من 10 ميغابايت.',
                uploadFailed: 'تعذّر رفع الملف. يُرجى المحاولة مرة أخرى.',
                network: 'تعذّر الاتصال بالخادم. تحقق من اتصالك وحاول مرة أخرى.',
                sessionExpired: 'انتهت جلستك. يُرجى تسجيل الدخول مرة أخرى.',
            },
        },
    };
    const T = I18N[LANG];

    // Sample values returned by the demo OCR (clearly flagged in the UI as demo data).
    const SAMPLE = {
        en: { firstName: 'Sara', lastName: 'Al-Ali', nationality: 'Kuwaiti', university: 'Kuwait University', major: 'Computer Engineering' },
        ar: { firstName: 'سارة', lastName: 'العلي', nationality: 'كويتية', university: 'جامعة الكويت', major: 'هندسة الحاسوب' },
    }[LANG];

    /* =================================================================
     * 4) HELPERS
     * ================================================================= */
    const esc = (v) => String(v ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
    // Arabic-Indic / Persian digits → ASCII, so "١٢٣" validates like "123".
    // Arabic-Indic and Persian digits to ASCII, and the Arabic decimal separator (٫) to a point — same as Text.Digits on the server.
    const digits = (v) => String(v ?? '').replace(/[٠-٩]/g, (c) => c.charCodeAt(0) - 0x0660).replace(/[۰-۹]/g, (c) => c.charCodeAt(0) - 0x06F0).replace(/٫/g, '.');
    const NUMERIC_FIELDS = new Set(['civilId', 'mobile', 'gpa', 'gradYear', 'langScore', 'otp', 'ieltsReading', 'ieltsListening', 'ieltsSpeaking', 'ieltsWriting', 'greVerbal', 'greQuant', 'greWriting', 'otherScore', 'otherMin', 'otherMax']);
    const pad = (n) => String(n).padStart(2, '0');
    const isoDay = (d) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
    const today = () => isoDay(new Date());
    const tomorrow = () => { const d = new Date(); d.setDate(d.getDate() + 1); return isoDay(d); };
    const parseDay = (s) => {
        const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(String(s || ''));
        if (!m) return null;
        const d = new Date(+m[1], +m[2] - 1, +m[3]);
        return d.getMonth() === +m[2] - 1 ? d : null;
    };
    const LOCALE = IS_EN ? 'en-US' : 'ar-KW-u-nu-latn';
    const fmtDay = (s) => { const d = parseDay(s); return d ? new Intl.DateTimeFormat(LOCALE, { day: 'numeric', month: 'long', year: 'numeric' }).format(d) : ''; };
    const fmtStamp = (iso) => new Intl.DateTimeFormat(LOCALE, { day: 'numeric', month: 'long', year: 'numeric' }).format(new Date(iso));
    const fmtTime = (iso) => new Intl.DateTimeFormat(LOCALE, { hour: '2-digit', minute: '2-digit' }).format(new Date(iso));
    const fmtSize = (b) => (b >= 1048576 ? `${(b / 1048576).toFixed(1)} MB` : `${Math.max(1, Math.round(b / 1024))} KB`);
    const listOr = (items) => {
        try { return new Intl.ListFormat(LOCALE, { type: 'disjunction' }).format(items); } catch { return items.join(' / '); }
    };
    const wait = (ms) => new Promise((resolve) => { setTimeout(resolve, ms); });
    const reducedMotion = () => window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    const programById = (id) => PROGRAMS.find((p) => p.id === id) || null;
    const optionList = (key) => Object.entries(T.opts[key]).map(([value, label]) => ({ value, label }));
    const optLabel = (key, value) => T.opts[key][value] || '';
    const isAccepted = (f) => CONFIG.mimeTypes.includes(f.type) || /\.(pdf|jpe?g|png)$/i.test(f.name);
    const fileMeta = (f) => ({ name: f.name, size: f.size, type: f.type });
    const EMAIL_RE = /^[^\s@]+@[^\s@]+\.[^\s@]{2,}$/;
    const GPA_RE = /^\d(?:\.\d{0,2})?$/;
    const hasErrors = (e) => Object.keys(e).length > 0;

    /**
     * Calls the back end. body: a plain object (sent as JSON) or FormData (files).
     * Resolves with the parsed JSON (or null); rejects with ApiError { status, code, errors, data }.
     * Every call sends X-Requested-With, which the server requires for changes (protection against cross-site requests).
     */
    class ApiError extends Error {
        constructor(status, data) {
            super(data?.error || `HTTP ${status}`);
            this.status = status;                        // 0 = no answer (offline or server down)
            this.code = data?.error || (status === 429 ? 'tooMany' : '');
            this.errors = data?.errors && !Array.isArray(data.errors) ? data.errors : {};
            this.data = data;
        }
    }
    async function api(method, url, body, { keepalive = false } = {}) {
        const headers = { 'X-Requested-With': 'fetch', Accept: 'application/json' };
        const init = { method, headers, credentials: 'same-origin', keepalive };
        if (body instanceof FormData) init.body = body;
        else if (body !== undefined) { headers['Content-Type'] = 'application/json'; init.body = JSON.stringify(body); }
        let res;
        try { res = await fetch(url, init); } catch { throw new ApiError(0, null); }
        const data = res.status === 204 ? null : await res.json().catch(() => null);
        if (!res.ok) throw new ApiError(res.status, data);
        return data;
    }

    const ICONS = {
        upload: '<path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"/><polyline points="17 8 12 3 7 8"/><line x1="12" y1="3" x2="12" y2="15"/>',
        file: '<path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><polyline points="14 2 14 8 20 8"/>',
        apply: '<path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><polyline points="14 2 14 8 20 8"/><line x1="8" y1="13" x2="16" y2="13"/><line x1="8" y1="17" x2="13" y2="17"/>',
        track: '<circle cx="6" cy="19" r="3"/><path d="M9 19h8.5a3.5 3.5 0 0 0 0-7h-11a3.5 3.5 0 0 1 0-7H15"/><circle cx="18" cy="5" r="3"/>',
        logout: '<path d="M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4"/><polyline points="16 17 21 12 16 7"/><line x1="21" y1="12" x2="9" y2="12"/>',
        check: '<polyline points="20 6 9 17 4 12"/>',
        calendar: '<rect x="3" y="4" width="18" height="18" rx="2"/><line x1="16" y1="2" x2="16" y2="6"/><line x1="8" y1="2" x2="8" y2="6"/><line x1="3" y1="10" x2="21" y2="10"/>',
        scan: '<path d="M3 7V5a2 2 0 0 1 2-2h2"/><path d="M17 3h2a2 2 0 0 1 2 2v2"/><path d="M21 17v2a2 2 0 0 1-2 2h-2"/><path d="M7 21H5a2 2 0 0 1-2-2v-2"/><line x1="7" y1="12" x2="17" y2="12"/>',
        menu: '<line x1="4" y1="6" x2="20" y2="6"/><line x1="4" y1="12" x2="20" y2="12"/><line x1="4" y1="18" x2="20" y2="18"/>',
        close: '<line x1="18" y1="6" x2="6" y2="18"/><line x1="6" y1="6" x2="18" y2="18"/>',
        mail: '<rect x="2" y="4" width="20" height="16" rx="2"/><path d="m22 7-10 6L2 7"/>',
        info: '<circle cx="12" cy="12" r="10"/><line x1="12" y1="16" x2="12" y2="12"/><line x1="12" y1="8" x2="12.01" y2="8"/>',
        lock: '<rect x="3" y="11" width="18" height="11" rx="2"/><path d="M7 11V7a5 5 0 0 1 10 0v4"/>',
        cloud: '<path d="M17.5 19H9a7 7 0 1 1 6.71-9h1.79a4.5 4.5 0 1 1 0 9Z"/>',
        edit: '<path d="M12 20h9"/><path d="M16.5 3.5a2.12 2.12 0 0 1 3 3L7 19l-4 1 1-4Z"/>',
        eye: '<path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z"/><circle cx="12" cy="12" r="3"/>',
        plus: '<line x1="12" y1="5" x2="12" y2="19"/><line x1="5" y1="12" x2="19" y2="12"/>',
        next: '<line x1="5" y1="12" x2="19" y2="12"/><polyline points="12 5 19 12 12 19"/>',
        prev: '<line x1="19" y1="12" x2="5" y2="12"/><polyline points="12 19 5 12 12 5"/>',
    };
    const FLIP = new Set(['logout', 'next', 'prev']); // mirrored in RTL
    const icon = (name) =>
        `<svg class="ga-ic${FLIP.has(name) ? ' ga-flip' : ''}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" focusable="false">${ICONS[name] || ''}</svg>`;

    // Shared with the admin page (admin.html / admin-en.html): data, labels and helpers bound to the page language.
    window.GA_SHARED = { CONFIG, PROGRAMS, COLLEGES, TESTS, REQ, T, LANG, IS_EN, esc, icon, fmtDay, fmtStamp, fmtTime, fmtSize, optLabel, programById, docList, testSummary, greSummary, otherSummary, api, ApiError };
    if (!root) return;

    /* =================================================================
     * 5) API — the ASP.NET back end (/api/*)
     * ================================================================= */
    const withFile = (file, extra = {}) => {
        const f = new FormData();
        if (file) f.append('file', file);
        Object.entries(extra).forEach(([k, v]) => f.append(k, v));
        return f;
    };

    const API = {
        config: () => api('GET', '/api/config'),
        me: () => api('GET', '/api/me'),
        // Sign-up step 1: reads the Civil ID (OCR). The server keeps the file only once the account exists.
        scanCivilId: (file) => api('POST', '/api/auth/civil-id/scan', withFile(file, { lang: LANG })),
        register(s, password) {
            const f = new FormData();
            f.append('civilIdFile', s.fileObj);
            ['firstName', 'lastName', 'birthday', 'nationality'].forEach((k) => f.append(k, s[k].trim()));
            f.append('civilId', digits(s.civilId).trim());
            f.append('email', s.email.trim());
            f.append('password', password);
            f.append('lang', LANG);
            return api('POST', '/api/auth/register', f);
        },
        signIn: (identifier, password) => api('POST', '/api/auth/signin', { identifier, password }),
        verify: (code) => api('POST', '/api/auth/verify', { code }),
        resend: () => api('POST', '/api/auth/resend', {}),
        signOut: () => api('POST', '/api/auth/signout', {}),
        application: () => api('GET', '/api/application'),
        saveDraft: (app, opts) => api('PUT', '/api/application', { step: app.step, maxStep: app.maxStep, data: app.data, declarations: app.declarations }, opts),
        // One document. The transcript, passport and score reports come back with the values read from them (demo values for now).
        upload: (key, file) => api('POST', `/api/application/documents/${encodeURIComponent(key)}`, withFile(file, { lang: LANG })),
        removeDocument: (id) => api('DELETE', `/api/application/documents/${encodeURIComponent(id)}`),
        submit: () => api('POST', '/api/application/submit', {}),
    };

    // Documents read automatically in Step 1: the fields they fill, and the step where those fields are checked.
    const TRANSCRIPT_EXTRA = 'transcriptExtra';   // transferred-course transcripts: any number may be added
    const AUTOFILL = {
        transcript: { fields: ['gpa', 'university', 'major', 'gradYear', 'gradDate'], step: 4 },
        passport: { fields: ['passportNo', 'passportExpiry'], step: 3 },
        langReport: { fields: ['langTest', 'langScore', 'langDate', 'ieltsReading', 'ieltsListening', 'ieltsSpeaking', 'ieltsWriting'], step: 4 },
        greReport: { fields: ['hasGre', 'greVerbal', 'greQuant', 'greWriting', 'greDate'], step: 4 },
    };

    // Error codes from the server → messages in the page language.
    const errText = (err, fallback = T.err.network) => {
        if (!err || err.status === 0) return T.err.network;
        return {
            signInError: T.signInError, locked: T.err.locked, tooMany: T.err.tooMany, tooSoon: T.err.tooSoon,
            emailFailed: T.err.emailFailed, fileType: T.err.fileType, fileTooLarge: T.err.fileTooLarge,
            deadlinePassed: T.err.deadlinePassed,
        }[err.code] || fallback;
    };
    const FIELD_ERRORS = {
        civilExists: 'civilExists', emailExists: 'emailExists', emailFormat: 'emailFormat', civilIdFormat: 'civilIdFormat',
        passwordRule: 'passwordRule', dateInvalid: 'dateInvalid', birthFuture: 'birthFuture', civilFile: 'civilFile',
        fileType: 'fileType', fileTooLarge: 'fileTooLarge', otpFormat: 'otpFormat', otpInvalid: 'otpInvalid', otpExpired: 'otpExpired',
    };
    const fieldErrors = (errors) => Object.fromEntries(Object.entries(errors).map(([k, code]) => [k, T.err[FIELD_ERRORS[code]] || T.err.required]));

    /* =================================================================
     * 6) SESSION — the signed-in applicant as the server returned it (GET /api/me)
     * ================================================================= */
    const session = { me: null, codesInServerLog: false };
    // The signed-in applicant with a verified email, or null. Shape: { civilId, email, verified, profile, app }.
    const account = () => (session.me?.verified ? session.me : null);
    // Signed in, but the email still needs verifying (after sign-up, or when signing in to an unverified account).
    const pending = () => (session.me && !session.me.verified ? session.me : null);

    function ensureApp(acct) {
        const app = acct.app;
        app.docs = { transcriptExtra: [], ...app.docs };
        app.autofill = app.autofill || {};
        app.declarations = [0, 1, 2, 3].map((i) => Boolean(app.declarations?.[i]));
        return app;
    }

    const fullName = (acct) => {
        const d = acct.app?.data || acct.profile;
        return `${d.firstName || ''} ${d.lastName || ''}`.trim();
    };

    /* =================================================================
     * 7) UI STATE
     * ================================================================= */
    const blankSignup = () => ({
        file: null, fileObj: null, scanned: false, note: '',
        firstName: '', lastName: '', birthday: '', civilId: '', nationality: '', confirm: false,
        email: '', confirmEmail: '',
    });
    const ui = {
        authTab: 'signin',      // 'signin' | 'signup'
        signupStep: 1,          // 1 Civil ID · 2 Email & Password · 3 Verify
        signup: blankSignup(),
        view: 'apply',          // 'apply' | 'track'
        navOpen: false,
        scanning: null,         // 'civil' | 'transcript' | null
        wf: null,               // Track Order: the application's workflow status, conditions, messages (loadWf)
        wfLoading: false,
        wfBusy: false,
        wfMsg: null,            // { part, ok, text }: the answer to the last workflow action
        wfKeys: {},             // Idempotency-Key per action, kept until the action succeeds
    };

    /* =================================================================
     * 8) FORM COMPONENTS
     * ================================================================= */
    const msgEl = (id) => `<p class="ga-msg" id="${id}-msg" hidden></p>`;

    function field({ name, label, type = 'text', value = '', hint = '', attrs = '', wide = false, readonly = false }) {
        const id = `ga-f-${name}`;
        const describedBy = [hint ? `${id}-hint` : '', `${id}-msg`].filter(Boolean).join(' ');
        return `
            <div class="ga-field${wide ? ' ga-field--wide' : ''}" data-field="${name}">
                <label class="ga-label" for="${id}">${esc(label)}</label>
                <input class="ga-input" id="${id}" name="${name}" type="${type}" value="${esc(value)}"${readonly ? ' readonly' : ' required'} ${attrs} aria-describedby="${describedBy}">
                ${hint ? `<p class="ga-hint" id="${id}-hint">${esc(hint)}</p>` : ''}
                ${msgEl(id)}
            </div>`;
    }

    function selectField({ name, label, value, options, wide = false }) {
        const id = `ga-f-${name}`;
        return `
            <div class="ga-field${wide ? ' ga-field--wide' : ''}" data-field="${name}">
                <label class="ga-label" for="${id}">${esc(label)}</label>
                <select class="ga-input ga-select" id="${id}" name="${name}" required aria-describedby="${id}-msg">
                    <option value="">${esc(T.selectPlaceholder)}</option>
                    ${options.map((o) => `<option value="${esc(o.value)}"${o.value === value ? ' selected' : ''}>${esc(o.label)}</option>`).join('')}
                </select>
                ${msgEl(id)}
            </div>`;
    }

    function radioGroup({ name, legend, value, options, variant = 'inline', wide = true, after = '' }) {
        const id = `ga-f-${name}`;
        return `
            <fieldset class="ga-fieldset ga-field${wide ? ' ga-field--wide' : ''}" data-field="${name}" aria-describedby="${id}-msg">
                <legend class="ga-label">${esc(legend)}</legend>
                <div class="ga-options ga-options--${variant}">
                    ${options.map((o, i) => `
                    <label class="ga-option">
                        <input type="radio" name="${name}" value="${esc(o.value)}"${o.value === value ? ' checked' : ''}${i === 0 ? ` id="${id}"` : ''} required>
                        <span class="ga-option-body">
                            <span class="ga-option-title">${esc(o.label)}</span>
                            ${o.sub ? `<span class="ga-option-sub">${esc(o.sub)}</span>` : ''}
                        </span>
                        ${o.tag ? `<span class="ga-option-tag">${esc(o.tag)}</span>` : ''}
                    </label>`).join('')}
                </div>
                ${after}
                ${msgEl(id)}
            </fieldset>`;
    }

    function checkbox({ name, label, checked, optional = false }) {
        const id = `ga-f-${name}`;
        return `
            <div class="ga-field ga-field--wide" data-field="${name}">
                <label class="ga-check" for="${id}">
                    <input type="checkbox" id="${id}" name="${name}"${checked ? ' checked' : ''}${optional ? '' : ' required'} aria-describedby="${id}-msg">
                    <span>${esc(label)}</span>
                </label>
                ${msgEl(id)}
            </div>`;
    }

    const fileChip = (f) => `
        <p class="ga-file">${icon('file')}<span class="ga-file-name"><bdi>${esc(f.name)}</bdi></span><span class="ga-file-size">${esc(fmtSize(f.size))}</span><span class="ga-badge ga-badge--ok">${esc(T.uploaded)}</span></p>`;

    function dropzone({ name, kind, file, scanning, scanningText }) {
        const id = `ga-f-${name}`;
        return `
            <div class="ga-field ga-field--wide" data-field="${name}">
                <label class="ga-drop${scanning ? ' is-scanning' : ''}" for="${id}" data-drop="${kind}">
                    <input class="ga-file-input" type="file" id="${id}" accept="${CONFIG.acceptAttr}" data-upload="${kind}"${scanning ? ' disabled' : ''} aria-describedby="${id}-msg">
                    ${scanning ? `
                        <span class="ga-drop-icon ga-drop-icon--scan">${icon('scan')}</span>
                        <span class="ga-drop-title">${esc(scanningText)}</span>
                        <span class="ga-progress" aria-hidden="true"><span></span></span>`
                    : `
                        <span class="ga-drop-icon">${icon('upload')}</span>
                        <span class="ga-drop-title">${esc(T.dropTitle)} <span class="ga-drop-browse">${esc(T.browse)}</span></span>
                        <span class="ga-drop-sub">${esc(T.dropFormats)}</span>`}
                </label>
                ${file && !scanning ? fileChip(file) : ''}
                ${msgEl(id)}
            </div>`;
    }

    const ocrHead = (chip, title, intro, tag = 'h2') => `
        <div class="ga-ocr-head">
            <span class="ga-chip">${icon('scan')}${esc(chip)}</span>
            <${tag} class="ga-sub-title">${esc(title)}</${tag}>
            <p class="ga-lead">${esc(intro)}</p>
        </div>`;

    const scanNote = (note) => {
        if (note === 'failed') return `<p class="ga-alert ga-alert--notice ga-field--wide">${icon('info')}<span>${esc(T.scanFailed)}</span></p>`;
        if (!note) return '';
        return `<p class="ga-alert ga-alert--info ga-field--wide">${icon('scan')}<span>${esc(T.scanDone)}${note === 'demo' ? ` ${esc(T.demoData)}` : ''}</span></p>`;
    };

    /* ---------- messages / validation display ---------- */
    function setMsg(wrap, type, text) {
        if (!wrap) return;
        const m = wrap.querySelector('.ga-msg');
        if (m) {
            m.textContent = text || '';
            m.hidden = !text;
            m.className = `ga-msg${text ? ` is-${type}` : ''}`;
        }
        const invalid = Boolean(text) && type === 'error';
        wrap.classList.toggle('is-invalid', invalid);
        wrap.querySelectorAll('input, select, textarea').forEach((el) => {
            if (invalid) el.setAttribute('aria-invalid', 'true'); else el.removeAttribute('aria-invalid');
        });
    }

    function showErrors(scope, errors, { focus = true } = {}) {
        scope.querySelectorAll('[data-field]').forEach((wrap) => {
            const name = wrap.dataset.field;
            if (errors[name]) setMsg(wrap, 'error', errors[name]);
            else if (LIVE[name]) runLive(name);
            else setMsg(wrap, '', '');
        });
        if (!focus) return;
        const first = scope.querySelector('[data-field].is-invalid');
        const target = first?.querySelector('input:not([disabled]), select, textarea, button');
        if (target) target.focus();
    }

    function showFormMsg(form, text) {
        const m = form.querySelector('[data-form-msg]');
        if (!m) return;
        m.textContent = text || '';
        m.hidden = !text;
    }

    /* ---------- live checks (GPA · language score · test date) ---------- */
    function scoreCheck(d) {
        const test = TESTS[d.langTest];
        const v = digits(d.langScore).trim();
        if (!test || !v) return null;
        const n = Number(v);
        if (!/^\d+(\.\d+)?$/.test(v) || n > test.max) return ['error', T.err.scoreRange(test.max)];
        if (d.langTest === 'toefl' && !Number.isInteger(n)) return ['error', T.err.scoreRange(test.max)];
        if (d.langTest === 'ielts' && !Number.isInteger(n * 2)) return ['error', T.err.ieltsStep];
        if (n < test.min) return ['error', T.err.scoreMin(test.label, test.minLabel)];
        if (d.langTest === 'ielts') {   // IELTS overall = band average rounded to the nearest 0.5
            const bands = IELTS_BANDS.map((k) => digits(d[k]).trim());
            if (bands.every((b) => b !== '' && !rangeCheck(b, SCALES.ieltsReading))) {
                const avg = Math.round((bands.reduce((a, b) => a + Number(b), 0) / 4) * 2) / 2;
                if (avg !== n) return ['warn', T.ieltsMismatch(avg.toFixed(1))];
            }
        }
        return ['ok', T.scoreOk(test.label, test.minLabel)];
    }

    // Range + step check for one score; returns an error message or ''.
    function rangeCheck(v, sc) {
        if (!/^\d+(\.\d+)?$/.test(v)) return T.err.number;
        const n = Number(v);
        if (n < sc.min || n > sc.max) return T.err.rangeBetween(sc.min, sc.max);
        if (sc.step === 1 && !Number.isInteger(n)) return T.err.rangeBetween(sc.min, sc.max);
        if (sc.step === 0.5 && !Number.isInteger(n * 2)) return T.err.halfStep;
        return '';
    }
    const scaleLive = (k) => (d) => { const v = digits(d[k]).trim(); if (!v) return null; const m = rangeCheck(v, SCALES[k]); return m ? ['error', m] : null; };
    const examDate = (v) => (!v ? null : !parseDay(v) ? ['error', T.err.dateInvalid] : v > today() ? ['error', T.err.testDateFuture] : ['ok', T.dateValid]);
    const num = (v) => { const t = digits(v).trim(); return /^\d+(\.\d+)?$/.test(t) ? Number(t) : null; };

    const LIVE = {
        gpa(d) {
            const v = digits(d.gpa).trim();
            if (!v) return null;
            if (!GPA_RE.test(v) || Number(v) > 4) return ['error', T.err.gpaFormat];
            return Number(v) >= REQ.minGpa ? ['ok', T.gpaOk] : ['warn', T.gpaLow];
        },
        langScore: scoreCheck,
        langDate(d) {
            const v = d.langDate;
            if (!v) return null;
            if (!parseDay(v)) return ['error', T.err.dateInvalid];
            if (v > today()) return ['error', T.err.testDateFuture];
            if (v < CONFIG.langTestMinDate) return ['error', T.err.testDateOld];
            return ['ok', T.dateOk];
        },
        ...Object.fromEntries(Object.keys(SCALES).map((k) => [k, scaleLive(k)])),
        greDate: (d) => examDate(d.greDate),     // the 2-year rule applies to English tests only
        otherDate: (d) => examDate(d.otherDate),
        otherMax(d) {
            if (!digits(d.otherMax).trim()) return null;
            const max = num(d.otherMax);
            return max === null || max <= 0 ? ['error', T.err.totalInvalid] : null;
        },
        otherMin(d) {
            if (!digits(d.otherMin).trim()) return null;
            const min = num(d.otherMin); const max = num(d.otherMax);
            if (min === null) return ['error', T.err.number];
            return max !== null && max > 0 && min > max ? ['error', T.err.minAboveTotal] : null;
        },
        otherScore(d) {
            if (!digits(d.otherScore).trim()) return null;
            const sc = num(d.otherScore); const min = num(d.otherMin); const max = num(d.otherMax);
            if (sc === null) return ['error', T.err.number];
            if (max !== null && max > 0 && sc > max) return ['error', T.err.scoreRange(max)];
            if (min === null || max === null || max <= 0 || min > max) return null;
            return sc >= min ? ['ok', T.otherOk(sc, max)] : ['warn', T.otherBelow(min)];
        },
    };

    function runLive(name) {
        const wrap = root.querySelector(`[data-field="${name}"]`);
        const app = account()?.app;
        if (!wrap || !app) return;
        const res = LIVE[name](app.data);
        setMsg(wrap, res ? res[0] : '', res ? res[1] : '');
    }

    /* =================================================================
     * 9) VALIDATION
     * ================================================================= */
    function docList(d) {
        const D = T.docs;
        // need: 'required' · 'conditional' (equivalency — enforced in Step 4 once the institution is known) · 'optional'
        // In Step 1 every document is listed; elsewhere, equivalency certificates that don't apply are left out.
        const showEquiv = (inst) => !d || !d.institution || d.institution === inst;
        return [
            { key: 'transcript', title: D.transcript, desc: D.transcriptDesc, need: 'required' },
            { key: 'gradCert', title: D.gradCert, desc: D.gradCertDesc, need: 'required' },
            { key: 'civilId', title: D.civilId, desc: D.civilIdDesc, need: 'required' },
            { key: 'passport', title: D.passport, desc: D.passportDesc, need: 'required' },
            { key: 'langReport', title: D.langReport, desc: D.langReportDesc, need: 'required' },
            showEquiv('outside') && { key: 'equivMohe', title: D.mohe, desc: D.moheDesc, need: 'conditional' },
            showEquiv('private') && { key: 'equivPuc', title: D.puc, desc: D.pucDesc, need: 'conditional' },
            (!d || d.hasGre) && { key: 'greReport', title: D.greReport, desc: D.greReportDesc, need: d ? 'required' : 'optional' },
            (!d || d.hasOther) && { key: 'otherReport', title: D.otherReport, desc: D.otherReportDesc, need: d ? 'required' : 'optional' },
            { key: 'recommendation', title: D.recommendation, desc: D.recommendationDesc, need: 'optional' },
        ].filter(Boolean);
    }

    function validateStep(n, app) {
        const d = app.data;
        const E = T.err;
        const e = {};
        const req = (k, msg = E.required) => { if (!String(d[k] ?? '').trim()) e[k] = msg; };
        const live = (k) => {
            if (!String(d[k] ?? '').trim()) { e[k] = E.required; return; }
            const r = LIVE[k](d);
            if (r && r[0] === 'error') e[k] = r[1];
        };

        if (n === 1) {
            docList(null).forEach((doc) => { if (doc.need === 'required' && !app.docs[doc.key]) e[`doc-${doc.key}`] = E.docMissing; });
        }
        if (n === 2) {
            req('program', E.choose);
            req('studyMode', E.choose);
            req('gradStatus', E.choose);
        }
        if (n === 3) {
            req('firstName'); req('lastName'); req('nationality'); req('address'); req('gender', E.choose);
            if (!parseDay(d.birthday)) e.birthday = d.birthday ? E.dateInvalid : E.required;
            else if (d.birthday >= today()) e.birthday = E.birthFuture;
            const mobile = digits(d.mobile).replace(/[\s-]/g, '');
            if (!mobile) e.mobile = E.required; else if (!/^\+?\d{8,15}$/.test(mobile)) e.mobile = E.mobile;
            const passport = String(d.passportNo || '').trim();
            if (!passport) e.passportNo = E.required; else if (!/^[A-Za-z0-9]{6,12}$/.test(passport)) e.passportNo = E.passportNo;
            if (!parseDay(d.passportExpiry)) e.passportExpiry = d.passportExpiry ? E.dateInvalid : E.required;
            else if (d.passportExpiry <= today()) e.passportExpiry = E.passportExpired;
        }
        if (n === 4) {
            live('gpa');
            req('university'); req('major');
            if (d.gradStatus === 'expected') {
                if (!parseDay(d.gradDate) || d.gradDate > '2030-12-31') e.gradDate = d.gradDate ? E.dateInvalid : E.required;
                else if (d.gradDate < today()) e.gradDate = E.gradDatePast;
            } else {
                const year = digits(d.gradYear).trim();
                if (!year) e.gradYear = E.required; else if (!/^\d{4}$/.test(year) || +year < 1970 || +year > 2030) e.gradYear = E.year;
            }
            if (!d.transcriptConfirm) e.transcriptConfirm = E.transcriptConfirm;
            if (!degreeOptions(d.program).includes(d.degree)) e.degree = E.choose;
            req('institution', E.choose);
            if (d.institution === 'outside' && !app.docs.equivMohe) e.institution = E.equivMissing.outside;
            if (d.institution === 'private' && !app.docs.equivPuc) e.institution = E.equivMissing.private;
            req('langTest', E.choose);
            if (TESTS[d.langTest]) live('langScore');
            if (d.langTest === 'ielts') IELTS_BANDS.forEach(live);
            live('langDate');
            if (d.hasGre) {
                ['greVerbal', 'greQuant', 'greWriting', 'greDate'].forEach(live);
                if (!app.docs.greReport) e.hasGre = E.examDocMissing.gre;
            }
            if (d.hasOther) {
                req('otherName'); ['otherMax', 'otherMin', 'otherScore', 'otherDate'].forEach(live);
                if (!app.docs.otherReport) e.hasOther = E.examDocMissing.other;
            }
        }
        if (n === 5 && !app.declarations.every(Boolean)) e.declarations = E.declarations;
        return e;
    }

    /* =================================================================
     * 10) VIEWS — auth
     * ================================================================= */
    const viewHeading = (extra = '') => `
        <header class="ga-head ${extra}">
            <h1 class="ga-title" id="ga-title" tabindex="-1">${esc(T.portalTitle)}</h1>
            <p class="ga-deadline">${icon('calendar')}<span>${esc(T.deadline)}</span></p>
        </header>`;

    // Sign-in screen masthead: kicker, title, deadline and a numbered index of the five programs
    const viewMasthead = () => `
        <header class="ga-masthead">
            <p class="ga-kicker">${esc(T.kicker)}</p>
            <h1 class="ga-title" id="ga-title" tabindex="-1">${esc(T.portalTitle)}</h1>
            <p class="ga-deadline">${icon('calendar')}<span>${esc(T.deadline)}</span></p>
            <section class="ga-index" aria-labelledby="ga-index-title">
                <h2 class="ga-index-title" id="ga-index-title">${esc(T.indexTitle)}</h2>
                <ol class="ga-index-list">
                    ${PROGRAMS.map((p, i) => `
                    <li><span class="ga-index-num" aria-hidden="true">0${i + 1}</span><span class="ga-index-name">${esc(p.name[LANG])}</span><span class="ga-index-college">${esc(COLLEGES[p.college][LANG])}</span></li>`).join('')}
                </ol>
            </section>
        </header>`;

    function viewAuth() {
        const tab = ui.authTab;
        const tabBtn = (key, label) => `
            <button type="button" class="ga-tab" role="tab" id="ga-tab-${key}" aria-selected="${tab === key}" aria-controls="ga-auth-panel" tabindex="${tab === key ? 0 : -1}" data-action="auth-tab" data-tab="${key}">${esc(label)}</button>`;
        return `
            <div class="ga-auth">
                ${viewMasthead()}
                <div class="ga-card ga-auth-card" aria-labelledby="ga-auth-heading">
                    <h2 class="ga-auth-heading" id="ga-auth-heading">${esc(T.authHeading)}</h2>
                    <p class="ga-auth-lead">${esc(T.authLead)}</p>
                    <div class="ga-tabs" role="tablist" aria-label="${esc(T.portalTitle)}">
                        ${tabBtn('signin', T.signIn)}${tabBtn('signup', T.createAccount)}
                    </div>
                    <div class="ga-tabpanel" id="ga-auth-panel" role="tabpanel" aria-labelledby="ga-tab-${tab}">
                        ${tab === 'signin' ? viewSignIn() : viewSignUp()}
                    </div>
                </div>
            </div>`;
    }

    function viewSignIn() {
        return `
            <form class="ga-form" data-form="signin" novalidate>
                ${field({ name: 'identifier', label: T.identifier, attrs: 'autocomplete="username" dir="auto"' })}
                ${field({ name: 'password', label: T.password, type: 'password', attrs: 'autocomplete="current-password"' })}
                <p class="ga-alert ga-alert--error" data-form-msg role="alert" hidden></p>
                <button type="submit" class="ga-btn ga-btn--primary ga-btn--block">${esc(T.signIn)}</button>
                <p class="ga-switch">${esc(T.noAccount)} <button type="button" class="ga-link" data-action="auth-tab" data-tab="signup">${esc(T.createAccount)}</button></p>
            </form>`;
    }

    function viewSignUp() {
        if (ui.signupStep === 3 && !pending()) ui.signupStep = 1;
        const cur = ui.signupStep;
        const steps = T.signupSteps.map((label, i) => {
            const n = i + 1;
            const state = n < cur ? 'is-done' : n === cur ? 'is-current' : '';
            return `<li class="ga-mini-step ${state}"${n === cur ? ' aria-current="step"' : ''}><span class="ga-mini-num">${n < cur ? icon('check') : n}</span><span class="ga-mini-label">${esc(label)}</span></li>`;
        }).join('');
        const body = cur === 1 ? viewSignupId() : cur === 2 ? viewSignupAccount() : viewSignupOtp();
        return `<ol class="ga-mini-steps">${steps}</ol>${body}`;
    }

    function viewSignupId() {
        const s = ui.signup;
        const scanning = ui.scanning === 'civil';
        return `
            <form class="ga-form" data-form="signup-id" novalidate>
                ${ocrHead(T.ocrChip, T.civilTitle, T.civilIntro)}
                ${dropzone({ name: 'civilIdFile', kind: 'civil', file: s.file, scanning, scanningText: T.scanningCivil })}
                <div class="ga-grid"${s.scanned && !scanning ? '' : ' hidden'}>
                    ${scanNote(s.note)}
                    ${field({ name: 'firstName', label: T.firstName, value: s.firstName, attrs: 'autocomplete="given-name"' })}
                    ${field({ name: 'lastName', label: T.lastName, value: s.lastName, attrs: 'autocomplete="family-name"' })}
                    ${field({ name: 'birthday', label: T.birthday, type: 'date', value: s.birthday, attrs: `max="${today()}" autocomplete="bday"` })}
                    ${field({ name: 'civilId', label: T.civilId, value: s.civilId, attrs: 'inputmode="numeric" maxlength="12" dir="ltr" autocomplete="off"' })}
                    ${field({ name: 'nationality', label: T.nationality, value: s.nationality, wide: true })}
                    ${checkbox({ name: 'confirm', label: T.confirmCivil, checked: s.confirm })}
                </div>
                <div class="ga-actions">
                    <button type="submit" class="ga-btn ga-btn--primary"${scanning ? ' disabled' : ''}>${esc(T.next)}${icon('next')}</button>
                </div>
                <p class="ga-switch">${esc(T.haveAccount)} <button type="button" class="ga-link" data-action="auth-tab" data-tab="signin">${esc(T.signIn)}</button></p>
            </form>`;
    }

    function viewSignupAccount() {
        const s = ui.signup;
        return `
            <form class="ga-form" data-form="signup-account" novalidate>
                ${field({ name: 'email', label: T.email, type: 'email', value: s.email, attrs: 'autocomplete="email" dir="ltr"' })}
                ${field({ name: 'confirmEmail', label: T.confirmEmail, type: 'email', value: s.confirmEmail, attrs: 'autocomplete="off" dir="ltr"' })}
                ${field({ name: 'password', label: T.password, type: 'password', hint: T.passwordHint, attrs: 'autocomplete="new-password"' })}
                <p class="ga-alert ga-alert--notice">${icon('mail')}<span>${esc(T.emailNotice)}</span></p>
                <p class="ga-alert ga-alert--error" data-form-msg role="alert" hidden></p>
                <div class="ga-actions">
                    <button type="button" class="ga-btn ga-btn--ghost" data-action="signup-back">${icon('prev')}${esc(T.back)}</button>
                    <button type="submit" class="ga-btn ga-btn--primary">${esc(T.createBtn)}</button>
                </div>
            </form>`;
    }

    function viewSignupOtp() {
        const acct = pending();
        return `
            <form class="ga-form" data-form="signup-otp" novalidate>
                <div class="ga-ocr-head">
                    <h2 class="ga-sub-title">${esc(T.verifyTitle)}</h2>
                    <p class="ga-lead">${esc(T.verifyIntro)} <strong><bdi dir="ltr">${esc(acct?.email)}</bdi></strong></p>
                </div>
                ${field({ name: 'otp', label: T.otpLabel, attrs: 'inputmode="numeric" autocomplete="one-time-code" maxlength="6" dir="ltr" placeholder="••••••"' })}
                <p class="ga-switch"><button type="button" class="ga-link" data-action="resend">${esc(T.resendCode)}</button></p>
                ${session.codesInServerLog ? `<p class="ga-alert ga-alert--info">${icon('info')}<span>${esc(T.otpServerLog)}</span></p>` : ''}
                <p class="ga-alert ga-alert--info" data-form-note role="status" hidden></p>
                <p class="ga-alert ga-alert--error" data-form-msg role="alert" hidden></p>
                <div class="ga-actions">
                    <button type="button" class="ga-btn ga-btn--ghost" data-action="signup-back">${icon('prev')}${esc(T.back)}</button>
                    <button type="submit" class="ga-btn ga-btn--primary">${esc(T.verifyBtn)}</button>
                </div>
            </form>`;
    }

    /* =================================================================
     * 11) VIEWS — dashboard
     * ================================================================= */
    function viewDashboard(acct) {
        const app = ensureApp(acct);
        const navBtn = (view, ic, label) => {
            const active = ui.view === view;
            // "Apply" shows its step list only while it is the open section; it folds when Track Order is opened.
            const expand = view === 'apply' && !app.submitted ? ` aria-expanded="${active}"${active ? ' aria-controls="ga-nav-steps"' : ''}` : '';
            return `<li><button type="button" class="ga-nav-btn${active ? ' is-active' : ''}" data-action="nav" data-view="${view}"${active ? ' aria-current="page"' : ''}${expand}>${icon(ic)}<span>${esc(label)}</span></button></li>`;
        };
        return `
            ${viewHeading('ga-head--dash')}
            <div class="ga-dash">
                <aside class="ga-side" aria-label="${esc(T.applicant)}">
                    <div class="ga-profile">
                        <div class="ga-profile-text">
                            <p class="ga-profile-name">${esc(fullName(acct))}</p>
                            <p class="ga-profile-id">${esc(T.civilId)}: <bdi dir="ltr">${esc(acct.civilId)}</bdi></p>
                        </div>
                        <button type="button" class="ga-nav-toggle" data-action="toggle-nav" aria-expanded="${ui.navOpen}" aria-controls="ga-nav">${icon(ui.navOpen ? 'close' : 'menu')}<span class="ga-sr">${esc(T.menu)}</span></button>
                    </div>
                    <nav class="ga-nav${ui.navOpen ? ' is-open' : ''}" id="ga-nav" aria-label="${esc(T.portalNav)}">
                        <ul>
                            ${navBtn('apply', 'apply', T.navApply)}
                            ${app.submitted || ui.view !== 'apply' ? '' : `<li><ol class="ga-nav-steps" id="ga-nav-steps" aria-label="${esc(T.progressLabel)}">${T.steps.map((label, i) => {
                                const n = i + 1;
                                const current = ui.view === 'apply' && app.step === n;
                                const cls = current ? 'is-current' : stepDone(n, app) ? 'is-done' : '';
                                return `<li class="${cls}"><button type="button" class="ga-nav-step" data-action="goto-nav" data-step="${n}"${current ? ' aria-current="step"' : ''}${n > app.maxStep ? ' disabled' : ''}><span class="ga-nav-step-num" aria-hidden="true">${n}</span><span>${esc(label)}</span></button></li>`;
                            }).join('')}</ol></li>`}
                            ${navBtn('track', 'track', T.navTrack)}
                            <li class="ga-nav-sep"><button type="button" class="ga-nav-btn ga-nav-btn--logout" data-action="logout">${icon('logout')}<span>${esc(T.navLogout)}</span></button></li>
                        </ul>
                    </nav>
                </aside>
                <section class="ga-work" aria-labelledby="ga-work-title">
                    ${ui.view === 'track' ? viewTrack(app) : viewApply(app)}
                </section>
            </div>`;
    }

    const savedText = (app) => (app.savedAt ? T.savedAt(fmtTime(app.savedAt)) : T.savedAuto);

    const stepDone = (n, app) => n !== app.step && n <= app.maxStep && n < 5 && !hasErrors(validateStep(n, app));

    function viewApply(app) {
        if (app.submitted) return viewLocked(app);
        const step = app.step;
        const stepper = T.steps.map((label, i) => {
            const n = i + 1;
            const done = stepDone(n, app);
            const cls = n === step ? 'is-current' : done ? 'is-done' : '';
            return `
                <li class="ga-stepper-item ${cls}">
                    <button type="button" class="ga-stepper-btn" data-action="goto" data-step="${n}"${n === step ? ' aria-current="step"' : ''}${n > app.maxStep ? ' disabled' : ''}>
                        <span class="ga-stepper-num">${done ? icon('check') : n}</span>
                        <span class="ga-stepper-label">${esc(label)}</span>
                    </button>
                </li>`;
        }).join('');
        const body = [viewDocsStep, viewStep1, viewStep2, viewStep3, viewStep5][step - 1](app);
        return `
            <div class="ga-work-head">
                <h2 class="ga-work-title" id="ga-work-title" tabindex="-1">${esc(T.applyTitle)}</h2>
                <p class="ga-saved" data-saved>${icon('cloud')}<span>${esc(savedText(app))}</span></p>
            </div>
            <ol class="ga-stepper" aria-label="${esc(T.progressLabel)}">${stepper}</ol>
            <form class="ga-card ga-step" data-form="wizard" novalidate>
                <header class="ga-step-head">
                    <p class="ga-step-kicker">${esc(T.stepOf(step))}</p>
                    <h3 class="ga-step-title" id="ga-step-title" tabindex="-1">${esc(T.steps[step - 1])}</h3>
                </header>
                <div class="ga-step-body">${body}</div>
                <footer class="ga-step-actions">
                    ${step > 1 ? `<button type="button" class="ga-btn ga-btn--ghost" data-action="prev">${icon('prev')}${esc(T.back)}</button>` : '<span></span>'}
                    <button type="submit" class="ga-btn ga-btn--primary" data-submit>${esc(step === 5 ? T.submit : T.continue)}${step < 5 ? icon('next') : ''}</button>
                </footer>
            </form>`;
    }

    /* ---------- Step 1: Program & Study Mode ---------- */
    function viewRequirements(programId) {
        const p = programById(programId);
        if (!p) return `<h4 class="ga-req-title">${icon('info')}${esc(T.reqTitle)}</h4><p class="ga-req-empty">${esc(T.reqEmpty)}</p>`;
        const item = (k, v, sub = '', wide = false) => `
            <div class="ga-req-item${wide ? ' ga-req-item--wide' : ''}"><dt>${esc(k)}</dt><dd>${esc(v)}</dd>${sub ? `<dd class="ga-req-sub">${esc(sub)}</dd>` : ''}</div>`;
        return `
            <h4 class="ga-req-title">${icon('info')}${esc(T.reqTitle)} <span>— ${esc(p.name[LANG])}</span></h4>
            <dl class="ga-req-grid">
                ${item(T.reqSeats, String(REQ.seats))}
                ${item(T.reqGpa, '3.0 / 4.0')}
                ${item(T.reqWeights, T.reqWeightsVal, T.reqPass)}
                ${item(T.reqLang, T.reqLangVal)}
                ${item(T.reqMajors, p.majors[LANG], '', true)}
                ${item(T.reqDegrees, listOr(p.accepted.map((k) => T.opts.degree[k])), '', true)}
            </dl>`;
    }

    function viewStep1(app) {
        const d = app.data;
        return `
            ${radioGroup({
                name: 'program', legend: T.programLegend, value: d.program, variant: 'cards',
                options: PROGRAMS.map((p) => ({ value: p.id, label: p.name[LANG], sub: COLLEGES[p.college][LANG], tag: T.msc })),
            })}
            ${radioGroup({ name: 'studyMode', legend: T.studyMode, value: d.studyMode, options: optionList('studyMode') })}
            ${radioGroup({ name: 'gradStatus', legend: T.gradStatus, value: d.gradStatus, options: optionList('gradStatus') })}
            <section class="ga-req" id="ga-req" aria-live="polite">${viewRequirements(d.program)}</section>`;
    }

    /* ---------- Step 2: Personal Information ---------- */
    function viewStep2(app) {
        const d = app.data;
        const acct = account();
        return `
            <p class="ga-alert ga-alert--info">${icon('scan')}<span>${esc(T.prefillNote)}</span></p>
            <div class="ga-grid">
                ${field({ name: 'firstName', label: T.firstName, value: d.firstName, attrs: 'autocomplete="given-name"' })}
                ${field({ name: 'lastName', label: T.lastName, value: d.lastName, attrs: 'autocomplete="family-name"' })}
                ${field({ name: 'civilIdRO', label: T.civilId, value: acct.civilId, readonly: true, hint: T.civilLocked, attrs: 'dir="ltr"' })}
                ${field({ name: 'birthday', label: T.birthday, type: 'date', value: d.birthday, attrs: `max="${today()}" autocomplete="bday"` })}
                ${field({ name: 'nationality', label: T.nationality, value: d.nationality })}
                ${field({ name: 'mobile', label: T.mobile, type: 'tel', value: d.mobile, attrs: 'inputmode="tel" autocomplete="tel" dir="ltr" placeholder="+965"' })}
                ${radioGroup({ name: 'gender', legend: T.gender, value: d.gender, wide: false, options: optionList('gender') })}
                ${field({ name: 'passportNo', label: T.passportNo, value: d.passportNo, attrs: 'autocomplete="off" dir="ltr" maxlength="12"' })}
                ${field({ name: 'passportExpiry', label: T.passportExpiry, type: 'date', value: d.passportExpiry, attrs: `min="${tomorrow()}"` })}
                ${field({ name: 'address', label: T.address, value: d.address, wide: true, attrs: 'autocomplete="street-address"' })}
            </div>`;
    }

    /* ---------- Step 3: Academic & Language ---------- */
    const scoreAttrs = (key) => {
        const t = TESTS[key];
        return t ? `min="0" max="${t.max}" step="${t.step}" placeholder="${t.minLabel}"` : 'min="0" step="any"';
    };

    function viewStep3(app) {
        const d = app.data;
        const filled = app.autofill.transcript === 'demo' || app.autofill.transcript === 'ok' || app.autofill.langReport === 'demo' || app.autofill.langReport === 'ok';
        return `
            ${filled ? `<p class="ga-alert ga-alert--info">${icon('scan')}<span>${esc(T.prefillAcademic)}${app.autofill.transcript === 'demo' ? ` ${esc(T.demoData)}` : ''}</span></p>` : ''}
            <div class="ga-grid">
                ${field({ name: 'gpa', label: T.gpa, value: d.gpa, attrs: 'inputmode="decimal" dir="ltr" maxlength="4" placeholder="0.00 – 4.00"' })}
                ${field({ name: 'university', label: T.university, value: d.university })}
                ${field({ name: 'major', label: T.major, value: d.major })}
                ${d.gradStatus === 'expected'
                    ? field({ name: 'gradDate', label: T.gradDateExpected, type: 'date', value: d.gradDate, hint: T.gradDateHint, attrs: `min="${today()}" max="2030-12-31"` })
                    : field({ name: 'gradYear', label: T.gradYear, value: d.gradYear, attrs: 'inputmode="numeric" maxlength="4" dir="ltr"' })}
                ${checkbox({ name: 'transcriptConfirm', label: T.transcriptConfirm, checked: d.transcriptConfirm })}
            </div>

            <h4 class="ga-section-title">${esc(T.degreeSection)}</h4>
            <div class="ga-grid">
                ${selectField({ name: 'degree', label: T.degreeType, value: d.degree, options: degreeOptions(d.program).map((k) => ({ value: k, label: T.opts.degree[k] })) })}
                ${radioGroup({
                    name: 'institution', legend: T.institution, value: d.institution, options: optionList('institution'),
                    after: `<p class="ga-hint" id="ga-equiv-hint" aria-live="polite">${esc(T.equivHint[d.institution] || '')}</p>`,
                })}
            </div>

            <h4 class="ga-section-title">${esc(T.langSection)}</h4>
            ${viewTestFields(d)}

            ${viewOptionalExams(d)}`;
    }

    // English test (required): TOEFL total, or IELTS overall + four band scores.
    function viewTestFields(d) {
        const t = d.langTest;
        const num = (name, label, sc) => field({ name, label, type: 'number', value: d[name], hint: T.rangeHint(sc.min, sc.max), attrs: `min="${sc.min}" max="${sc.max}" step="${sc.step}" inputmode="decimal" dir="ltr"` });
        const select = selectField({ name: 'langTest', label: T.langTest, value: t, options: optionList('langTest') });
        const scoreLabel = t === 'ielts' ? T.langScoreOverall : T.langScore;
        return `
            <div class="ga-grid ga-grid--3">
                ${select}
                ${TESTS[t] ? field({ name: 'langScore', label: scoreLabel, type: 'number', value: d.langScore, attrs: `${scoreAttrs(t)} dir="ltr"` }) : ''}
                ${field({ name: 'langDate', label: T.langDate, type: 'date', value: d.langDate, hint: T.langDateHint, attrs: `min="${CONFIG.langTestMinDate}" max="${today()}"` })}
            </div>
            ${t === 'ielts' ? `
            <fieldset class="ga-fieldset ga-subscores">
                <legend class="ga-label">${esc(T.ieltsBands)}</legend>
                <div class="ga-grid ga-grid--4">
                    ${num('ieltsReading', T.bands.reading, SCALES.ieltsReading)}
                    ${num('ieltsListening', T.bands.listening, SCALES.ieltsListening)}
                    ${num('ieltsSpeaking', T.bands.speaking, SCALES.ieltsSpeaking)}
                    ${num('ieltsWriting', T.bands.writing, SCALES.ieltsWriting)}
                </div>
            </fieldset>` : ''}`;
    }

    // Optional sections: GRE, and one other exam. Ticking the box opens the fields.
    function viewOptionalExams(d) {
        const tag = `<span class="ga-option-tag">${esc(T.optionalTag)}</span>`;
        const note = `<p class="ga-hint">${esc(T.optionalExamNote)}</p>`;
        const num = (name, label, sc) => field({ name, label, type: 'number', value: d[name], hint: T.rangeHint(sc.min, sc.max), attrs: `min="${sc.min}" max="${sc.max}" step="${sc.step}" inputmode="decimal" dir="ltr"` });
        const free = (name, label, hint = '') => field({ name, label, type: 'number', value: d[name], hint, attrs: 'min="0" step="any" inputmode="decimal" dir="ltr"' });
        const date = (name, label) => field({ name, label, type: 'date', value: d[name], attrs: `max="${today()}"` });
        return `
            <h4 class="ga-section-title">${esc(T.greSection)} ${tag}</h4>
            <div class="ga-optional">
                ${checkbox({ name: 'hasGre', label: T.greToggle, checked: d.hasGre, optional: true })}
                ${d.hasGre ? `
                ${note}
                <div class="ga-grid ga-grid--4">
                    ${num('greVerbal', T.greVerbal, SCALES.greVerbal)}
                    ${num('greQuant', T.greQuant, SCALES.greQuant)}
                    ${num('greWriting', T.greWriting, SCALES.greWriting)}
                    ${date('greDate', T.greDate)}
                </div>` : ''}
            </div>

            <h4 class="ga-section-title">${esc(T.otherSection)} ${tag}</h4>
            <div class="ga-optional">
                ${checkbox({ name: 'hasOther', label: T.otherToggle, checked: d.hasOther, optional: true })}
                ${d.hasOther ? `
                ${note}
                <div class="ga-grid">
                    ${field({ name: 'otherName', label: T.otherName, value: d.otherName, attrs: 'autocomplete="off"' })}
                    ${date('otherDate', T.otherDate)}
                    ${free('otherScore', T.otherScore)}
                    ${free('otherMax', T.otherMax)}
                    ${free('otherMin', T.otherMin, T.otherMinHint)}
                </div>` : ''}
            </div>`;
    }

    // One-line summaries for the review screen and the admin page.
    function testSummary(d) {
        const v = (k) => digits(d[k]).trim() || '—';
        const date = d.langDate ? ` · ${fmtDay(d.langDate)}` : '';
        if (d.langTest === 'ielts') return `IELTS Academic — ${v('langScore')} (${T.bands.reading} ${v('ieltsReading')} · ${T.bands.listening} ${v('ieltsListening')} · ${T.bands.speaking} ${v('ieltsSpeaking')} · ${T.bands.writing} ${v('ieltsWriting')})${date}`;
        if (d.langTest === 'toefl') return `TOEFL iBT — ${v('langScore')}${date}`;
        return '';
    }
    function greSummary(d) {
        if (!d.hasGre) return '';
        const v = (k) => digits(d[k]).trim() || '—';
        return `${T.greVerbal} ${v('greVerbal')} · ${T.greQuant} ${v('greQuant')} · ${T.greWriting} ${v('greWriting')}${d.greDate ? ` · ${fmtDay(d.greDate)}` : ''}`;
    }
    function otherSummary(d) {
        if (!d.hasOther) return '';
        const v = (k) => digits(d[k]).trim() || '—';
        return `${d.otherName || '—'} — ${v('otherScore')} / ${v('otherMax')} (${T.otherMin}: ${v('otherMin')})${d.otherDate ? ` · ${fmtDay(d.otherDate)}` : ''}`;
    }

    /* ---------- Step 4: Required Documents ---------- */
    function docCard(doc, n, app) {
        const f = app.docs[doc.key];
        const id = `ga-f-doc-${doc.key}`;
        const source = f?.source === 'signup' ? T.docs.fromSignup : '';
        const auto = AUTOFILL[doc.key];
        const scanning = ui.scanning === `doc:${doc.key}` || (doc.key === 'transcript' && ui.scanning === `doc:${TRANSCRIPT_EXTRA}`);
        const progressText = auto && ui.scanning === `doc:${doc.key}` ? T.reading : T.uploading;
        const autoState = app.autofill[doc.key];
        const needBadge = { required: T.required, conditional: T.ifApplicable, optional: T.optional }[doc.need || 'required'];
        const extras = doc.key === 'transcript' ? app.docs.transcriptExtra : [];
        return `
            <article class="ga-doc${f ? ' is-done' : ''}${scanning ? ' is-scanning' : ''}${doc.need === 'optional' ? ' is-optional' : ''}" data-field="doc-${doc.key}" aria-labelledby="${id}-title">
                <span class="ga-doc-icon" aria-hidden="true">${icon(scanning ? 'scan' : f ? 'check' : 'file')}</span>
                <div class="ga-doc-body">
                    <h4 class="ga-doc-title" id="${id}-title"><span class="ga-doc-num">${n}.</span> ${esc(doc.title)}</h4>
                    <p class="ga-doc-desc">${esc(doc.desc)}</p>
                    ${auto && !f && !scanning ? `<p class="ga-doc-auto">${icon('scan')}<span>${esc(T.fills(auto.step))}</span></p>` : ''}
                    ${scanning ? `<p class="ga-doc-auto">${icon(auto ? 'scan' : 'upload')}<span>${esc(progressText)}</span></p><span class="ga-progress" aria-hidden="true"><span></span></span>` : ''}
                    ${auto && f && !scanning && autoState ? `<p class="ga-doc-auto${autoState === 'failed' ? ' is-failed' : ''}">${icon(autoState === 'failed' ? 'info' : 'check')}<span>${esc(autoState === 'failed' ? T.autoFailed(auto.step) : T.autoFilled(auto.step))}</span></p>` : ''}
                    ${f ? `<p class="ga-doc-file">${icon('file')}<bdi>${esc(f.name)}</bdi><span>${esc(fmtSize(f.size))}</span>${source ? `<span>· ${esc(source)}</span>` : ''}</p>` : ''}
                    ${extras.length ? `<ul class="ga-doc-extra">${extras.map((x, i) => `
                        <li>${icon('file')}<bdi>${esc(x.name)}</bdi><span>${esc(fmtSize(x.size))}</span><button type="button" class="ga-link ga-link--danger" data-action="remove-extra" data-index="${i}" aria-label="${esc(T.remove)}: ${esc(x.name)}">${esc(T.remove)}</button></li>`).join('')}</ul>` : ''}
                    ${msgEl(id)}
                </div>
                <div class="ga-doc-actions">
                    ${f ? `<span class="ga-badge ga-badge--ok">${esc(T.uploaded)}</span>` : `<span class="ga-badge${doc.need === 'required' ? ' ga-badge--req' : ''}">${esc(needBadge)}</span>`}
                    <label class="ga-btn ga-btn--ghost ga-btn--sm ga-upload-btn">
                        <input class="ga-file-input" type="file" id="${id}" accept="${CONFIG.acceptAttr}" data-upload="doc" data-doc="${doc.key}"${scanning ? ' disabled' : ''} aria-describedby="${id}-title ${id}-msg">
                        ${icon('upload')}<span>${esc(f ? T.replace : T.upload)}</span>
                    </label>
                    ${doc.key === 'transcript' ? `
                    <label class="ga-btn ga-btn--text ga-btn--sm ga-upload-btn">
                        <input class="ga-file-input" type="file" accept="${CONFIG.acceptAttr}" data-upload="extra" multiple>
                        ${icon('plus')}<span>${esc(T.docs.addTranscript)}</span>
                    </label>` : ''}
                </div>
            </article>`;
    }

    function viewDocsStep(app) {
        return `
            <p class="ga-alert ga-alert--info">${icon('info')}<span>${esc(T.docsIntro)}</span></p>
            <div class="ga-docs">${docList(null).map((doc, i) => docCard(doc, i + 1, app)).join('')}</div>`;
    }

    /* ---------- Step 5: Review, Declarations & Submit ---------- */
    function viewReview(app, editable) {
        const d = app.data;
        const p = programById(d.program);
        const rows = (pairs) => `<dl class="ga-review-grid">${pairs.map(([k, v]) => `<div><dt>${esc(k)}</dt><dd><bdi>${esc(v || '—')}</bdi></dd></div>`).join('')}</dl>`;
        const section = (step, body) => `
            <section class="ga-review">
                <header class="ga-review-head">
                    <h4>${esc(T.steps[step - 1])}</h4>
                    ${editable ? `<button type="button" class="ga-btn ga-btn--ghost ga-btn--sm" data-action="goto" data-step="${step}" aria-label="${esc(T.edit)}: ${esc(T.steps[step - 1])}">${icon('edit')}${esc(T.edit)}</button>` : ''}
                </header>
                ${body}
            </section>`;
        const extraCount = app.docs.transcriptExtra.length;
        const docs = docList(d).map((doc) => {
            const f = app.docs[doc.key];
            const name = f ? `${f.name}${doc.key === 'transcript' && extraCount ? ` (+${extraCount})` : ''}` : (doc.need === 'optional' ? T.notProvided : T.notUploaded);
            return [doc.title, name];
        });
        return `<div class="ga-reviews">${[
            section(1, rows(docs)),
            section(2, rows([
                [T.program, p ? `${p.name[LANG]} — ${COLLEGES[p.college][LANG]}` : ''],
                [T.studyMode, optLabel('studyMode', d.studyMode)],
                [T.gradStatus, optLabel('gradStatus', d.gradStatus)],
            ])),
            section(3, rows([
                [T.firstName, d.firstName], [T.lastName, d.lastName],
                [T.civilId, account()?.civilId], [T.birthday, fmtDay(d.birthday)],
                [T.nationality, d.nationality], [T.mobile, d.mobile],
                [T.gender, optLabel('gender', d.gender)], [T.passportNo, d.passportNo],
                [T.passportExpiry, fmtDay(d.passportExpiry)], [T.address, d.address],
            ])),
            section(4, rows([
                [T.gpa, d.gpa], [T.university, d.university], [T.major, d.major],
                d.gradStatus === 'expected' ? [T.gradDateExpected, fmtDay(d.gradDate)] : [T.gradYear, d.gradYear],
                [T.degreeType, optLabel('degree', d.degree)], [T.institution, optLabel('institution', d.institution)],
                [T.langSection, testSummary(d)],
                [T.greSection, greSummary(d) || T.notProvided],
                [T.otherSection, otherSummary(d) || T.notProvided],
            ])),
        ].join('')}</div>`;
    }

    function viewStep5(app) {
        return `
            <p class="ga-lead">${esc(T.reviewIntro)}</p>
            ${viewReview(app, true)}
            <fieldset class="ga-fieldset ga-field ga-decl" data-field="declarations" aria-describedby="ga-f-declarations-msg">
                <legend class="ga-section-title">${esc(T.declTitle)}</legend>
                ${T.decl.map((txt, i) => `
                <label class="ga-check">
                    <input type="checkbox" name="decl${i}"${app.declarations[i] ? ' checked' : ''} required>
                    <span>${esc(txt)}</span>
                </label>`).join('')}
                ${msgEl('ga-f-declarations')}
            </fieldset>
            <p class="ga-alert ga-alert--error" data-form-msg role="alert" hidden></p>`;
    }

    function viewLocked(app) {
        return `
            <div class="ga-work-head">
                <h2 class="ga-work-title" id="ga-work-title" tabindex="-1">${esc(T.applyTitle)}</h2>
            </div>
            <div class="ga-card ga-locked">
                <span class="ga-locked-icon" aria-hidden="true">${icon('lock')}</span>
                <div class="ga-locked-text">
                    <h3>${esc(T.lockedTitle)}</h3>
                    <p>${esc(T.lockedText)} <strong><bdi dir="ltr">${esc(app.submitted.ref)}</bdi></strong></p>
                </div>
                <button type="button" class="ga-btn ga-btn--primary" data-action="nav" data-view="track">${esc(T.goTrack)}</button>
            </div>
            <div class="ga-card ga-step">${viewReview(app, false)}</div>`;
    }

    /* ---------- Track Order ---------- */
    function viewTrack(app) {
        const head = `<div class="ga-work-head"><h2 class="ga-work-title" id="ga-work-title" tabindex="-1">${esc(T.trackTitle)}</h2></div>`;
        const inquiry = `
            <p class="ga-inquiry">${icon('mail')}<span>${esc(T.inquiries)} <a href="mailto:${CONFIG.inquiriesEmail}"><bdi dir="ltr">${CONFIG.inquiriesEmail}</bdi></a></span></p>`;
        if (!app.submitted) {
            return `${head}
                <div class="ga-card ga-empty">
                    <span class="ga-empty-icon" aria-hidden="true">${icon('file')}</span>
                    <p>${esc(T.noApp)}</p>
                    <button type="button" class="ga-btn ga-btn--primary" data-action="nav" data-view="apply">${esc(T.startApp)}</button>
                </div>${inquiry}`;
        }
        const s = app.submitted;
        const p = programById(app.data.program);
        const stage = Math.min(Math.max(s.stage || 0, 0), T.stages.length - 1);
        const decided = s.decision === 'accepted' || s.decision === 'rejected';
        // The stage list stays as it was; the status label and the card below come from the workflow.
        const wfStatus = ui.wf?.appId === s.applicationId && !ui.wf.error ? ui.wf.status : null;
        const items = T.stages.map((st, i) => {
            const cls = i < stage || (decided && i === stage) ? 'is-done' : i === stage ? 'is-current' : '';
            return `
                <li class="ga-tl-item ${cls}"${i === stage ? ' aria-current="step"' : ''}>
                    <span class="ga-tl-dot" aria-hidden="true">${i <= stage ? icon('check') : i + 1}</span>
                    <div class="ga-tl-body">
                        <p class="ga-tl-title">${esc(st.t)}</p>
                        ${st.d ? `<p class="ga-tl-desc">${esc(st.d)}</p>` : ''}
                    </div>
                </li>`;
        }).join('');
        return `${head}
            <div class="ga-card ga-track-head">
                <dl class="ga-track-grid">
                    <div><dt>${esc(T.refId)}</dt><dd class="ga-ref"><bdi dir="ltr">${esc(s.ref)}</bdi></dd></div>
                    <div><dt>${esc(T.program)}</dt><dd>${esc(p ? p.name[LANG] : '—')}</dd></div>
                    <div><dt>${esc(T.studyMode)}</dt><dd>${esc(optLabel('studyMode', app.data.studyMode) || '—')}</dd></div>
                    <div><dt>${esc(T.submittedOn)}</dt><dd>${esc(fmtStamp(s.at))}</dd></div>
                </dl>
                <p class="ga-status"><span>${esc(T.status)}</span>${wfStatus
                    ? `<span class="ga-badge ga-badge--${decided ? s.decision : 'gold'}">${esc(IS_EN ? wfStatus.labelEn : wfStatus.labelAr)}</span>`
                    : decided
                        ? `<span class="ga-badge ga-badge--${s.decision}">${esc(T.decision[s.decision])}</span>`
                        : `<span class="ga-badge ga-badge--gold">${esc(T.stages[stage].t)}</span>`}</p>
            </div>
            ${decided ? `<div class="ga-decision ga-decision--${s.decision}" role="status"><p class="ga-decision-label">${esc(T.decision[s.decision])}</p><p>${esc(T.decisionText[s.decision])}</p></div>` : ''}
            ${viewWf(app)}
            <div class="ga-card ga-timeline-card">
                <h3 class="ga-section-title">${esc(T.timelineTitle)}</h3>
                <ol class="ga-timeline">${items}</ol>
            </div>
            ${inquiry}`;
    }

    /* ---------- Track Order: what Admissions asks of the applicant (the workflow) ---------- */
    // Read from /api/applications/{id}/status. Every button is one of the actions the server lists as
    // available to this applicant now; the server checks each one again when it is used.
    const newKey = () => (crypto.randomUUID ? crypto.randomUUID() : `${Date.now()}-${Math.random().toString(16).slice(2)}`);

    async function loadWf(appId) {
        if (ui.wfLoading) return;
        ui.wfLoading = true;
        try {
            const base = `/api/applications/${appId}`;
            const status = await api('GET', `${base}/status`);
            const has = (a) => status.availableActions.some((x) => x.action === a);
            const [conditions, messages, documents] = await Promise.all([
                status.openConditions || has('submitConditionEvidence') || status.decision ? api('GET', `${base}/conditions`) : [],
                api('GET', `${base}/messages`),
                status.correction?.status === 'Open' ? api('GET', `${base}/documents`) : [],
            ]);
            ui.wf = { appId, status, conditions, messages, documents };
        } catch (err) {
            ui.wfLoading = false;
            if (err.status === 401) { sessionEnded(); return; }
            ui.wf = { appId, error: true };
        }
        ui.wfLoading = false;
        if (ui.view === 'track' && account()?.app?.submitted) render();
    }

    // The application (its legacy stage and decision) and the workflow, both read again.
    async function wfReload() {
        const acct = account();
        if (!acct?.app?.submitted) return;
        try {
            acct.app = await API.application();
            ensureApp(acct);
        } catch (err) {
            if (err.status === 401) { sessionEnded(); return; }
        }
        if (acct.app.submitted) await loadWf(acct.app.submitted.applicationId);
    }

    // A command: sends the version on screen (If-Match) so a change made meanwhile is not overwritten,
    // and an Idempotency-Key kept until the action succeeds, so a double click or a retry is applied once.
    async function wfCall(name, method, url, body) {
        ui.wfKeys[name] = ui.wfKeys[name] || newKey();
        const headers = { 'X-Requested-With': 'fetch', Accept: 'application/json', 'Idempotency-Key': ui.wfKeys[name] };
        if (ui.wf?.status) headers['If-Match'] = String(ui.wf.status.version);
        const init = { method, headers, credentials: 'same-origin' };
        if (body instanceof FormData) init.body = body;
        else if (body !== undefined) { headers['Content-Type'] = 'application/json'; init.body = JSON.stringify(body); }
        let res;
        try { res = await fetch(url, init); } catch { throw new ApiError(0, null); }
        const data = res.status === 204 ? null : await res.json().catch(() => null);
        if (!res.ok) throw new ApiError(res.status, data);
        delete ui.wfKeys[name];
        return data;
    }

    const wfDocTitle = (key) => (key === TRANSCRIPT_EXTRA ? T.wf.extraTranscript : docList(null).find((d) => d.key === key)?.title || key);
    const wfFieldLabel = (key) => (typeof T[key] === 'string' ? T[key] : key);

    function wfError(err) {
        const E = T.wf.err;
        if (err.status === 0) return T.err.network;
        if (err.code === 'correctionIncomplete') return `${E.correctionIncomplete} ${(err.data?.details?.documents || []).map(wfDocTitle).join('، ')}`;
        if (err.code === 'incomplete') return `${E.incomplete} ${(err.data?.errors || []).map((x) => wfFieldLabel(x.field)).join('، ')}`;
        const field = Object.values(err.errors || {})[0];
        return E[err.code] || T.err[field] || E[field] || E.generic;
    }

    async function wfRun(part, name, run, okText) {
        if (ui.wfBusy) return;
        ui.wfBusy = true;
        ui.wfMsg = null;
        root.querySelectorAll('[data-wf] button, [data-wf] input, [data-wf] textarea').forEach((el) => { el.disabled = true; });
        let ok = false;
        try {
            await run();
            ok = true;
            ui.wfMsg = { part, ok: true, text: okText };
        } catch (err) {
            if (err.status === 401) { ui.wfBusy = false; sessionEnded(); return; }
            ui.wfMsg = { part, ok: false, text: wfError(err) };
            if (err.code === 'staleVersion') ok = true;   // read it again, then the applicant can try once more
        }
        ui.wfBusy = false;
        if (ok) await wfReload();
        else render();
        announce(ui.wfMsg.text);
        root.querySelector(`[data-wf-part="${part}"]`)?.scrollIntoView({ block: 'nearest' });
    }

    function viewWf(app) {
        const W = ui.wf;
        if (!W || W.appId !== app.submitted.applicationId) return '';
        if (W.error) return `<div class="ga-card ga-wf" data-wf><p class="ga-msg is-error">${esc(T.wf.err.load)}</p></div>`;
        const S = W.status;
        const X = T.wf;
        const has = (a, target) => S.availableActions.some((x) => x.action === a && (target === undefined || x.targetId === target));
        const msg = (part) => {
            const m = ui.wfMsg?.part === part ? ui.wfMsg : null;
            return `<p class="ga-msg${m ? (m.ok ? ' is-ok' : ' is-error') : ''}" data-wf-msg role="status"${m ? '' : ' hidden'}>${esc(m?.text || '')}</p>`;
        };
        const when = (iso) => `${fmtStamp(iso)} · ${fmtTime(iso)}`;
        const parts = [];

        // Corrections: replace the documents asked for, correct the fields asked for, then send.
        const c = S.correction;
        if (c && c.status === 'Open') {
            const replaced = (key) => W.documents.some((d) => d.key === key && d.isCurrent && new Date(d.uploadedAt) >= new Date(c.requestedAt));
            const docs = c.items.filter((i) => i.kind === 'Document').map((i) => `
                <li class="ga-wf-item">
                    <p class="ga-wf-name">${esc(wfDocTitle(i.key))} ${replaced(i.key) ? `<span class="ga-badge ga-badge--ok">${esc(X.correction.replaced)}</span>` : ''}</p>
                    ${i.instructions ? `<p class="ga-wf-text"><bdi>${esc(i.instructions)}</bdi></p>` : ''}
                    ${has('editCorrections') ? `<label class="ga-btn ga-btn--ghost ga-btn--sm ga-wf-file">${icon('upload')}<span>${esc(replaced(i.key) ? X.correction.again : X.correction.upload)}</span>
                        <input class="ga-sr" type="file" accept="${CONFIG.acceptAttr}" data-wf-doc="${esc(i.key)}"></label>` : ''}
                </li>`).join('');
            const fields = c.items.filter((i) => i.kind === 'Field');
            const fieldForm = fields.length && has('editCorrections') ? `
                <form class="ga-wf-form" data-form="wf-fields" novalidate>
                    ${fields.map((i) => `
                        <div class="ga-field" data-field="wf-fix-${esc(i.key)}">
                            <label class="ga-label" for="ga-wf-fix-${esc(i.key)}">${esc(wfFieldLabel(i.key))}</label>
                            ${i.instructions ? `<p class="ga-hint"><bdi>${esc(i.instructions)}</bdi></p>` : ''}
                            <input class="ga-input" id="ga-wf-fix-${esc(i.key)}" name="wf-fix-${esc(i.key)}" data-key="${esc(i.key)}" value="${esc(app.data[i.key] ?? '')}">
                        </div>`).join('')}
                    <button type="submit" class="ga-btn ga-btn--ghost ga-btn--sm">${esc(X.correction.saveFields)}</button>
                </form>` : '';
            parts.push(`
                <section class="ga-wf-part" data-wf-part="correction" aria-labelledby="ga-wf-correction">
                    <h3 class="ga-wf-title" id="ga-wf-correction">${esc(X.correction.title)}</h3>
                    <p class="ga-wf-text"><bdi>${esc(c.instructions)}</bdi></p>
                    <p class="ga-wf-meta">${esc(X.correction.due(when(c.deadline)))}</p>
                    ${docs ? `<ul class="ga-wf-list">${docs}</ul>` : ''}
                    ${fieldForm}
                    ${has('resubmit') ? `<button type="button" class="ga-btn ga-btn--primary" data-action="wf-act" data-wf-action="resubmit">${esc(X.correction.resubmit)}</button>` : ''}
                    ${msg('correction')}
                </section>`);
        } else if (c && c.status === 'Expired') {
            parts.push(`<section class="ga-wf-part"><p class="ga-msg is-warn">${esc(X.err.correctionExpired)}</p></section>`);
        }

        // Interview
        const i = S.nextInterview;
        if (i) {
            const mode = X.interview.mode[i.mode] || i.mode;
            parts.push(`
                <section class="ga-wf-part" data-wf-part="interview" aria-labelledby="ga-wf-interview">
                    <h3 class="ga-wf-title" id="ga-wf-interview">${esc(X.interview.title)}</h3>
                    <dl class="ga-wf-facts">
                        <div><dt>${esc(X.interview.when)}</dt><dd>${esc(when(i.startsAt))} (${esc(X.interview.minutes(i.durationMinutes))})</dd></div>
                        <div><dt>${esc(X.interview.how)}</dt><dd>${esc(mode)}</dd></div>
                        ${i.location ? `<div><dt>${esc(X.interview.location)}</dt><dd><bdi>${esc(i.location)}</bdi></dd></div>` : ''}
                        ${i.meetingUrl ? `<div><dt>${esc(X.interview.link)}</dt><dd><a href="${esc(i.meetingUrl)}" target="_blank" rel="noopener"><bdi dir="ltr">${esc(i.meetingUrl)}</bdi></a></dd></div>` : ''}
                    </dl>
                    ${i.confirmedAt ? `<p class="ga-msg is-ok">${esc(X.interview.confirmed)}</p>`
                        : has('confirmInterview', i.id) ? `<button type="button" class="ga-btn ga-btn--primary" data-action="wf-act" data-wf-action="confirmInterview" data-target="${i.id}">${esc(X.interview.confirm)}</button>` : ''}
                    ${msg('interview')}
                </section>`);
        }

        // Decision and offer
        const o = S.offer;
        if (S.decision && (S.decision.message || o)) {
            const pendingConditions = o?.status === 'Pending' && !has('acceptOffer') && S.openConditions > 0;
            parts.push(`
                <section class="ga-wf-part" data-wf-part="offer" aria-labelledby="ga-wf-offer">
                    <h3 class="ga-wf-title" id="ga-wf-offer">${esc(X.offer.outcome[S.decision.outcome] || X.offer.title)}</h3>
                    ${S.decision.message ? `<p class="ga-wf-text"><bdi>${esc(S.decision.message)}</bdi></p>` : ''}
                    ${o ? `<p class="ga-wf-meta">${esc(o.status === 'Pending' ? X.offer.answerBy(when(o.expiresAt)) : X.offer.status[o.status] || o.status)}</p>` : ''}
                    ${pendingConditions ? `<p class="ga-msg is-warn">${esc(X.offer.conditionsFirst)}</p>` : ''}
                    ${has('acceptOffer') || has('declineOffer') ? `
                        <div class="ga-wf-buttons">
                            ${has('acceptOffer') ? `<button type="button" class="ga-btn ga-btn--primary" data-action="wf-act" data-wf-action="acceptOffer">${esc(X.offer.accept)}</button>` : ''}
                        </div>
                        ${has('declineOffer') ? `
                        <details class="ga-wf-more">
                            <summary>${esc(X.offer.decline)}</summary>
                            <form class="ga-wf-form" data-form="wf-decline" novalidate>
                                <p class="ga-wf-text">${esc(X.offer.declineText)}</p>
                                <label class="ga-label" for="ga-wf-decline-reason">${esc(X.reason)}</label>
                                <textarea class="ga-input ga-wf-textarea" id="ga-wf-decline-reason" name="wf-reason" rows="3" maxlength="2000"></textarea>
                                <button type="submit" class="ga-btn ga-btn--reject ga-btn--sm">${esc(X.offer.decline)}</button>
                            </form>
                        </details>` : ''}` : ''}
                    ${msg('offer')}
                </section>`);
        }

        // Conditions
        if (W.conditions.length) {
            const items = W.conditions.map((x) => `
                <li class="ga-wf-item">
                    <p class="ga-wf-name"><bdi>${esc(x.title)}</bdi> <span class="ga-badge ${['Satisfied', 'Waived'].includes(x.status) ? 'ga-badge--ok' : x.status === 'Rejected' || x.status === 'Expired' ? 'ga-badge--rejected' : 'ga-badge--gold'}">${esc(X.conditions.status[x.status] || x.status)}</span></p>
                    ${x.description ? `<p class="ga-wf-text"><bdi>${esc(x.description)}</bdi></p>` : ''}
                    ${x.deadline ? `<p class="ga-wf-meta">${esc(X.conditions.due(fmtStamp(x.deadline)))}</p>` : ''}
                    ${x.feedback ? `<p class="ga-wf-text"><strong>${esc(X.conditions.feedback)}:</strong> <bdi>${esc(x.feedback)}</bdi></p>` : ''}
                    ${has('submitConditionEvidence', x.id) ? `
                    <form class="ga-wf-form" data-form="wf-evidence" data-id="${x.id}" novalidate>
                        <label class="ga-label" for="ga-wf-ev-file-${x.id}">${esc(X.conditions.file)}</label>
                        <input class="ga-input ga-wf-fileinput" id="ga-wf-ev-file-${x.id}" type="file" name="wf-file" accept="${CONFIG.acceptAttr}">
                        <label class="ga-label" for="ga-wf-ev-note-${x.id}">${esc(X.conditions.note)}</label>
                        <textarea class="ga-input ga-wf-textarea" id="ga-wf-ev-note-${x.id}" name="wf-note" rows="2" maxlength="2000"></textarea>
                        <button type="submit" class="ga-btn ga-btn--ghost ga-btn--sm">${esc(X.conditions.send)}</button>
                    </form>` : ''}
                </li>`).join('');
            parts.push(`
                <section class="ga-wf-part" data-wf-part="conditions" aria-labelledby="ga-wf-conditions">
                    <h3 class="ga-wf-title" id="ga-wf-conditions">${esc(X.conditions.title)}</h3>
                    <ul class="ga-wf-list">${items}</ul>
                    ${msg('conditions')}
                </section>`);
        }

        // Messages with Admissions (internal staff notes are never sent to the applicant)
        if (W.messages.length || has('sendMessage')) {
            const list = W.messages.map((m) => `
                <li class="ga-wf-item ga-wf-item--${m.from === 'applicant' ? 'me' : 'them'}">
                    <p class="ga-wf-meta">${esc(X.messages.from[m.from] || m.from)} · ${esc(when(m.at))}</p>
                    <p class="ga-wf-text ga-wf-body"><bdi>${esc(m.body)}</bdi></p>
                </li>`).join('');
            parts.push(`
                <section class="ga-wf-part" data-wf-part="messages" aria-labelledby="ga-wf-messages">
                    <h3 class="ga-wf-title" id="ga-wf-messages">${esc(X.messages.title)}</h3>
                    ${list ? `<ul class="ga-wf-list">${list}</ul>` : `<p class="ga-wf-meta">${esc(X.messages.none)}</p>`}
                    ${has('sendMessage') ? `
                    <form class="ga-wf-form" data-form="wf-message" novalidate>
                        <label class="ga-label" for="ga-wf-message">${esc(X.messages.label)}</label>
                        <textarea class="ga-input ga-wf-textarea" id="ga-wf-message" name="wf-body" rows="3" maxlength="4000"></textarea>
                        <button type="submit" class="ga-btn ga-btn--ghost ga-btn--sm">${esc(X.messages.send)}</button>
                    </form>` : ''}
                    ${msg('messages')}
                </section>`);
        }

        // Withdrawal
        if (has('withdraw')) {
            parts.push(`
                <section class="ga-wf-part" data-wf-part="withdraw">
                    <details class="ga-wf-more">
                        <summary>${esc(X.withdraw.link)}</summary>
                        <form class="ga-wf-form" data-form="wf-withdraw" novalidate>
                            <p class="ga-wf-text">${esc(X.withdraw.text)}</p>
                            <label class="ga-label" for="ga-wf-withdraw-reason">${esc(X.reason)}</label>
                            <textarea class="ga-input ga-wf-textarea" id="ga-wf-withdraw-reason" name="wf-reason" rows="3" maxlength="2000"></textarea>
                            <button type="submit" class="ga-btn ga-btn--reject ga-btn--sm">${esc(X.withdraw.button)}</button>
                        </form>
                    </details>
                    ${msg('withdraw')}
                </section>`);
        }

        // The answer to an action whose section is gone now (corrections sent, application withdrawn) leads the card.
        const m = ui.wfMsg;
        if (m && !parts.some((x) => x.includes(`data-wf-part="${m.part}"`))) {
            parts.unshift(`<section class="ga-wf-part"><p class="ga-msg ${m.ok ? 'is-ok' : 'is-error'}" role="status">${esc(m.text)}</p></section>`);
        }
        if (!parts.length) return '';
        return `<div class="ga-card ga-wf" data-wf>${parts.join('')}</div>`;
    }

    function wfAction(btn) {
        const S = ui.wf?.status;
        if (!S) return;
        const name = btn.dataset.wfAction;
        const target = btn.dataset.target ? Number(btn.dataset.target) : undefined;
        const a = S.availableActions.find((x) => x.action === name && (target === undefined || x.targetId === target));
        if (!a) return;
        const part = { resubmit: 'correction', confirmInterview: 'interview', acceptOffer: 'offer' }[name];
        wfRun(part, name, () => wfCall(name, a.method, a.href, {}), T.wf.done[name]);
    }

    function wfSubmit(form) {
        const S = ui.wf?.status;
        if (!S) return;
        const action = (name, target) => S.availableActions.find((x) => x.action === name && (target === undefined || x.targetId === target));
        const text = (n) => (form.elements[n]?.value || '').trim();
        switch (form.dataset.form) {
            case 'wf-fields': {
                const a = action('editCorrections');
                const data = Object.fromEntries([...form.querySelectorAll('input[data-key]')].map((x) => [x.dataset.key, x.value.trim()]));
                if (a) wfRun('correction', 'editCorrections', () => wfCall('editCorrections', a.method, a.href, { data }), T.wf.done.editCorrections);
                break;
            }
            case 'wf-decline': {
                const a = action('declineOffer');
                if (a) wfRun('offer', 'declineOffer', () => wfCall('declineOffer', a.method, a.href, { reason: text('wf-reason') || null }), T.wf.done.declineOffer);
                break;
            }
            case 'wf-withdraw': {
                const a = action('withdraw');
                if (a) wfRun('withdraw', 'withdraw', () => wfCall('withdraw', a.method, a.href, { reason: text('wf-reason') || null }), T.wf.done.withdraw);
                break;
            }
            case 'wf-evidence': {
                const id = Number(form.dataset.id);
                const a = action('submitConditionEvidence', id);
                const file = form.elements['wf-file']?.files?.[0];
                if (!a) break;
                if (!file && !text('wf-note')) { ui.wfMsg = { part: 'conditions', ok: false, text: T.wf.err.evidenceRequired }; render(); break; }
                const body = new FormData();
                if (file) body.append('file', file);
                body.append('note', text('wf-note'));
                wfRun('conditions', `evidence-${id}`, () => wfCall(`evidence-${id}`, a.method, a.href, body), T.wf.done.submitConditionEvidence);
                break;
            }
            case 'wf-message': {
                const a = action('sendMessage');
                if (!a) break;
                if (!text('wf-body')) { ui.wfMsg = { part: 'messages', ok: false, text: T.err.required }; render(); break; }
                wfRun('messages', 'sendMessage', () => wfCall('sendMessage', a.method, a.href, { body: text('wf-body') }), T.wf.done.sendMessage);
                break;
            }
            default:
                break;
        }
    }

    function wfUpload(input) {
        const key = input.dataset.wfDoc;
        const file = input.files?.[0];
        const appId = ui.wf?.appId;
        input.value = '';
        if (!file || !appId) return;
        const body = new FormData();
        body.append('file', file);
        body.append('lang', LANG);
        wfRun('correction', `upload-${key}`, () => wfCall(`upload-${key}`, 'POST', `/api/applications/${appId}/corrections/documents/${encodeURIComponent(key)}`, body),
            T.wf.done.upload(wfDocTitle(key)));
    }

    /* =================================================================
     * 12) RENDER
     * ================================================================= */
    const live = document.createElement('p');
    live.className = 'ga-sr';
    live.setAttribute('aria-live', 'polite');
    root.after(live);
    const announce = (msg) => {
        live.textContent = '';
        setTimeout(() => { live.textContent = msg; }, 60);
    };

    function render(focusSel) {
        const acct = account();
        root.innerHTML = acct && acct.verified ? viewDashboard(acct) : viewAuth();
        const sub = acct?.verified ? acct.app?.submitted : null;
        if (ui.view === 'track' && sub?.applicationId && ui.wf?.appId !== sub.applicationId) loadWf(sub.applicationId);
        if (root.querySelector('[data-form="wizard"]')) Object.keys(LIVE).forEach(runLive);
        if (!focusSel) return;
        const el = root.querySelector(focusSel);
        if (!el) return;
        el.focus({ preventScroll: true });
        if (root.getBoundingClientRect().top < 0) root.scrollIntoView({ behavior: reducedMotion() ? 'auto' : 'smooth', block: 'start' });
    }

    /* ---------- draft auto-save (PUT /api/application) ---------- */
    let saveTimer = 0;
    let saving = null;        // the save in flight
    let saveAgain = false;    // something changed while it was in flight
    function setSavedLabel(text) {
        const label = root.querySelector('[data-saved] span');
        const app = account()?.app;
        if (label && app) label.textContent = text || savedText(app);
    }
    function persist({ keepalive = false } = {}) {
        clearTimeout(saveTimer);
        saveTimer = 0;
        const app = account()?.app;
        if (!app || app.submitted) return Promise.resolve();
        if (saving) { saveAgain = true; return saving; }
        saving = API.saveDraft(app, { keepalive })
            .then((r) => { if (r?.savedAt) app.savedAt = r.savedAt; setSavedLabel(); })
            .catch((err) => {
                if (err.status === 401) sessionEnded();
                else if (err.status === 409) reloadApp();     // submitted in another tab
                else setSavedLabel(T.saveFailed);
            })
            .finally(() => {
                saving = null;
                if (saveAgain) { saveAgain = false; persist(); }
            });
        return saving;
    }
    const scheduleSave = () => { clearTimeout(saveTimer); saveTimer = setTimeout(persist, 500); };
    // Waits until every change made so far is on the server.
    async function flushSave() {
        if (saveTimer) persist();
        while (saving) await saving;   // eslint-disable-line no-await-in-loop
    }
    window.addEventListener('pagehide', () => { if (saveTimer) persist({ keepalive: true }); });

    /* =================================================================
     * 13) ACTIONS
     * ================================================================= */
    function enterDashboard() {
        Object.assign(ui, { signup: blankSignup(), signupStep: 1, authTab: 'signin', navOpen: false, wf: null, wfMsg: null, wfKeys: {} });
        ui.view = account().app?.submitted ? 'track' : 'apply';
        render('#ga-work-title');
    }

    // The server no longer recognises the sign-in (expired, or signed out elsewhere).
    function sessionEnded() {
        session.me = null;
        clearTimeout(saveTimer);
        saveTimer = 0;
        Object.assign(ui, { view: 'apply', navOpen: false, authTab: 'signin', signupStep: 1, signup: blankSignup(), scanning: null });
        render('#ga-f-identifier');
        const form = root.querySelector('[data-form="signin"]');
        if (form) showFormMsg(form, T.err.sessionExpired);
    }

    // Replaces the local copy of the application with the server's (e.g. it was submitted in another tab).
    async function reloadApp() {
        const acct = account();
        if (!acct) return;
        try {
            acct.app = await API.application();
            ensureApp(acct);
            render('#ga-work-title');
        } catch (err) {
            if (err.status === 401) sessionEnded();
        }
    }

    const showNote = (form, text) => {
        const n = form?.querySelector('[data-form-note]');
        if (!n) return;
        n.textContent = text || '';
        n.hidden = !text;
    };

    async function onSignIn(form) {
        const id = digits(form.elements.identifier.value).trim();
        const pw = form.elements.password.value;
        const e = {};
        if (!id) e.identifier = T.err.required;
        if (!pw) e.password = T.err.required;
        showFormMsg(form, '');
        if (hasErrors(e)) return showErrors(form, e);
        showErrors(form, {}, { focus: false });
        const btn = form.querySelector('[type="submit"]');
        btn.disabled = true;
        try {
            session.me = await API.signIn(id, pw);
        } catch (err) {
            btn.disabled = false;
            showFormMsg(form, errText(err, T.signInError));
            form.elements.password.value = '';
            form.elements.password.focus();
            return undefined;
        }
        if (pending()) {
            // The email was never verified: a new code has been sent; continue at the verification step.
            Object.assign(ui, { authTab: 'signup', signupStep: 3 });
            return render('#ga-f-otp');
        }
        return enterDashboard();
    }

    function onSignupId(form) {
        const s = ui.signup;
        const E = T.err;
        const e = {};
        if (!s.file || !s.fileObj) e.civilIdFile = E.civilFile;
        else {
            ['firstName', 'lastName', 'nationality'].forEach((k) => { if (!s[k].trim()) e[k] = E.required; });
            if (!parseDay(s.birthday)) e.birthday = s.birthday ? E.dateInvalid : E.required;
            else if (s.birthday >= today()) e.birthday = E.birthFuture;
            const cid = digits(s.civilId).trim();
            if (!cid) e.civilId = E.required;
            else if (!/^\d{12}$/.test(cid)) e.civilId = E.civilIdFormat;
            if (!s.confirm) e.confirm = E.confirm;
        }
        if (hasErrors(e)) return showErrors(form, e);
        ui.signupStep = 2;
        return render('#ga-f-email');
    }

    async function onSignupAccount(form) {
        const s = ui.signup;
        const E = T.err;
        const e = {};
        const email = s.email.trim();
        const confirm = s.confirmEmail.trim();
        const pw = form.elements.password.value;
        if (!email) e.email = E.required;
        else if (!EMAIL_RE.test(email)) e.email = E.emailFormat;
        if (!confirm) e.confirmEmail = E.required;
        else if (confirm.toLowerCase() !== email.toLowerCase()) e.confirmEmail = E.emailMatch;
        if (!pw) e.password = E.required;
        else if (pw.length < 8 || !/\p{L}/u.test(pw) || !/\d/.test(pw)) e.password = E.passwordRule;
        if (hasErrors(e)) return showErrors(form, e);

        const btn = form.querySelector('[type="submit"]');
        btn.disabled = true;
        showFormMsg(form, '');
        try {
            session.me = await API.register(s, pw);
        } catch (err) {
            btn.disabled = false;
            if (err.code === 'emailFailed') {
                // The account exists but the email did not go out: continue to verification, where "Send a new code" retries.
                session.me = await API.me().catch(() => null);
                if (pending()) {
                    ui.signupStep = 3;
                    render('#ga-f-otp');
                    return showFormMsg(root.querySelector('[data-form="signup-otp"]'), T.err.emailFailed);
                }
            }
            const f = err.errors;
            if (['civilId', 'civilIdFile', 'firstName', 'lastName', 'birthday', 'nationality'].some((k) => f[k])) {
                ui.signupStep = 1;   // e.g. an account with this Civil ID already exists
                render();
                return showErrors(root.querySelector('[data-form="signup-id"]'), fieldErrors(f));
            }
            if (hasErrors(f)) return showErrors(form, fieldErrors(f));
            return showFormMsg(form, errText(err));
        }
        ui.signupStep = 3;
        return render('#ga-f-otp');
    }

    async function onOtp(form) {
        const code = digits(form.elements.otp.value).trim();
        showFormMsg(form, '');
        showNote(form, '');
        if (!/^\d{6}$/.test(code)) return showErrors(form, { otp: T.err.otpFormat });
        if (!pending()) { ui.signupStep = 1; return render(); }
        const btn = form.querySelector('[type="submit"]');
        btn.disabled = true;
        try {
            session.me = await API.verify(code);
        } catch (err) {
            btn.disabled = false;
            if (err.status === 401) return sessionEnded();
            if (err.errors.otp) return showErrors(form, fieldErrors({ otp: err.errors.otp }));
            return showFormMsg(form, errText(err));
        }
        return enterDashboard();
    }

    async function onResend(btn) {
        const form = btn.closest('form');
        btn.disabled = true;
        showFormMsg(form, '');
        showNote(form, '');
        try {
            await API.resend();
            showNote(form, T.codeResent);
            announce(T.codeResent);
        } catch (err) {
            if (err.status === 401) { sessionEnded(); return; }
            showFormMsg(form, errText(err));
        } finally {
            btn.disabled = false;
        }
    }

    async function logout() {
        await flushSave();
        try { await API.signOut(); } catch { /* the cookie expires on its own */ }
        session.me = null;
        Object.assign(ui, { view: 'apply', navOpen: false, authTab: 'signin', signupStep: 1, signup: blankSignup(), scanning: null });
        render('#ga-title');
    }

    function goStep(n) {
        const app = account()?.app;
        if (!app || app.submitted || !(n >= 1 && n <= 5) || n > app.maxStep || n === app.step) return;
        // Moving forward through the stepper still requires every step in between to be complete.
        for (let s = app.step; s < n; s += 1) {
            const errs = validateStep(s, app);
            if (hasErrors(errs)) {
                if (s !== app.step) { app.step = s; persist(); render('#ga-step-title'); }
                showErrors(root.querySelector('[data-form="wizard"]'), errs);
                return;
            }
        }
        app.step = n;
        persist();
        render('#ga-step-title');
    }

    function onWizardSubmit(form) {
        const app = account()?.app;
        if (!app || app.submitted) return;
        if (app.step < 5) {
            const errs = validateStep(app.step, app);
            if (hasErrors(errs)) { showErrors(form, errs); return; }
            app.step += 1;
            app.maxStep = Math.max(app.maxStep, app.step);
            persist();
            render('#ga-step-title');
            return;
        }
        submitApplication(form);
    }

    function showStepErrors(app, s) {
        app.step = s;
        persist();
        render('#ga-step-title');
        showErrors(root.querySelector('[data-form="wizard"]'), validateStep(s, app));
        announce(T.err.fixStep(s));
    }

    async function submitApplication(form) {
        const acct = account();
        const app = acct.app;
        for (let s = 1; s <= 4; s += 1) {
            if (hasErrors(validateStep(s, app))) { showStepErrors(app, s); return; }
        }
        const errs = validateStep(5, app);
        showFormMsg(form, '');
        if (hasErrors(errs)) { showErrors(form, errs); return; }
        if (today() > CONFIG.deadline) { showFormMsg(form, T.err.deadlinePassed); return; }

        const btn = form.querySelector('[data-submit]');
        btn.disabled = true;
        btn.textContent = T.submitting;
        try {
            await flushSave();   // the server checks what it has stored, so send the latest changes first
            acct.app = await API.submit();
            ensureApp(acct);
            ui.view = 'track';
            render('#ga-work-title');
            announce(T.submittedAnnounce(acct.app.submitted.ref));
        } catch (err) {
            btn.disabled = false;
            btn.textContent = T.submit;
            if (err.status === 401) { sessionEnded(); return; }
            if (err.status === 409) { reloadApp(); return; }
            // The server found a problem the browser did not (e.g. a document is missing on the server): open that step.
            if (err.code === 'incomplete' && err.data?.step >= 1 && err.data.step <= 5) {
                if (err.data.step < 5) { showStepErrors(app, err.data.step); return; }
                showFormMsg(form, T.err.declarations);
                return;
            }
            showFormMsg(form, errText(err, T.err.submitFailed));
        }
    }

    /* ---------- uploads + OCR ---------- */
    async function runCivilScan(file) {
        Object.assign(ui.signup, { file: fileMeta(file), fileObj: file });
        ui.scanning = 'civil';
        render();
        announce(T.scanningCivil);
        try {
            const r = await API.scanCivilId(file);
            if (!r || r.failed) throw new Error('unreadable');
            const f = r.fields || {};
            Object.assign(ui.signup, {
                firstName: f.firstName || '', lastName: f.lastName || '', birthday: f.birthday || '',
                civilId: f.civilId || '', nationality: f.nationality || '', note: r.demo ? 'demo' : 'ok',
            });
        } catch {
            ui.signup.note = 'failed';   // the applicant types the details in
        }
        Object.assign(ui.signup, { scanned: true, confirm: false });
        ui.scanning = null;
        if (account() || ui.authTab !== 'signup' || ui.signupStep !== 1) return;
        render('#ga-f-firstName');
        announce(ui.signup.note === 'failed' ? T.scanFailed : T.scanDone);
    }

    // Uploads one document to the server. Documents in AUTOFILL come back with values read from them.
    async function uploadDoc(key, file, app) {
        const cfg = AUTOFILL[key];
        const wrapName = key === TRANSCRIPT_EXTRA ? 'doc-transcript' : `doc-${key}`;
        ui.scanning = `doc:${key}`;
        render();
        announce(cfg ? T.reading : T.uploading);
        let failed = '';
        try {
            const r = await API.upload(key, file);
            if (key === TRANSCRIPT_EXTRA) app.docs.transcriptExtra = [...app.docs.transcriptExtra, r.doc];
            else app.docs[key] = r.doc;
            if (cfg) {
                // The server has already written these values into the stored form; keep this copy the same.
                Object.entries(r.fields || {}).forEach(([k, v]) => { if (k in app.data) app.data[k] = typeof v === 'boolean' ? v : String(v); });
                app.autofill[key] = r.autofill;
                if (key === 'transcript') app.data.transcriptConfirm = false;
                scheduleSave();
            }
        } catch (err) {
            if (err.status === 401) { ui.scanning = null; sessionEnded(); return; }
            failed = errText(err, T.err.uploadFailed);
        }
        ui.scanning = null;
        if (account()?.app !== app || ui.view !== 'apply' || app.step !== 1) return;
        render(`[data-field="${wrapName}"] input[type="file"]`);
        if (failed) {
            setMsg(root.querySelector(`[data-field="${wrapName}"]`), 'error', failed);
            announce(failed);
            return;
        }
        announce(cfg ? (app.autofill[key] === 'failed' ? T.autoFailed(cfg.step) : T.autoFilled(cfg.step)) : T.fileAdded(file.name));
    }

    async function handleFiles(kind, files, docKey) {
        const list = files.filter(Boolean);
        if (!list.length || ui.scanning) return;
        const wrapName = { civil: 'civilIdFile', extra: 'doc-transcript' }[kind] || `doc-${docKey}`;
        const bad = list.some((f) => !isAccepted(f)) ? T.err.fileType : list.some((f) => f.size > CONFIG.maxBytes) ? T.err.fileTooLarge : '';
        if (bad) {
            setMsg(root.querySelector(`[data-field="${wrapName}"]`), 'error', bad);
            return;
        }
        if (kind === 'civil') { runCivilScan(list[0]); return; }
        const app = account()?.app;
        if (!app || app.submitted) return;
        if (kind === 'doc') { uploadDoc(docKey, list[0], app); return; }
        if (kind === 'extra') {
            for (const f of list) await uploadDoc(TRANSCRIPT_EXTRA, f, app);   // eslint-disable-line no-await-in-loop
        }
    }

    function removeExtra(btn, app) {
        const doc = app.docs.transcriptExtra[Number(btn.dataset.index)];
        if (!doc) return;
        btn.disabled = true;
        API.removeDocument(doc.id).then(() => {
            app.docs.transcriptExtra = app.docs.transcriptExtra.filter((x) => x !== doc);
            render();
            root.querySelector('[data-field="doc-transcript"] input[type="file"]')?.focus();
        }).catch((err) => {
            if (err.status === 401) { sessionEnded(); return; }
            btn.disabled = false;
            setMsg(root.querySelector('[data-field="doc-transcript"]'), 'error', errText(err, T.err.uploadFailed));
        });
    }

    /* ---------- field changes ---------- */
    function onFieldChange(el) {
        const form = el.closest('form[data-form]');
        if (!form || !el.name || el.type === 'file') return;
        const value = el.type === 'checkbox' ? el.checked : (NUMERIC_FIELDS.has(el.name) ? digits(el.value) : el.value);

        if (form.dataset.form !== 'wizard') {
            if (el.name in ui.signup && el.name !== 'file') ui.signup[el.name] = value;
            const wrap = el.closest('[data-field]');
            if (wrap?.classList.contains('is-invalid')) setMsg(wrap, '', '');
            return;
        }

        const app = account()?.app;
        if (!app || app.submitted) return;
        const d = app.data;
        let fieldName = el.name;
        if (/^decl\d$/.test(el.name)) {
            app.declarations[Number(el.name.slice(4))] = el.checked;
            fieldName = 'declarations';
        } else if (el.name in d) {
            d[el.name] = value;
        } else return;

        if (LIVE[fieldName]) runLive(fieldName);
        else {
            const wrap = root.querySelector(`[data-field="${fieldName}"]`);
            if (wrap?.classList.contains('is-invalid')) setMsg(wrap, '', '');
        }
        if (el.name === 'program') {
            if (!degreeOptions(d.program).includes(d.degree)) d.degree = '';
            const panel = root.querySelector('#ga-req');
            if (panel) panel.innerHTML = viewRequirements(d.program);
        }
        if (el.name === 'hasGre' || el.name === 'hasOther') {   // open or close the optional exam section
            scheduleSave();
            render(`#ga-f-${el.name}`);
            return;
        }
        if (el.name === 'langTest' && el.type !== 'text') {   // swap the score fields for the chosen test
            scheduleSave();
            render('#ga-f-langTest');
            return;
        }
        if (IELTS_BANDS.includes(el.name)) runLive('langScore');
        if (el.name === 'otherMin' || el.name === 'otherMax') { runLive('otherMin'); runLive('otherScore'); }
        if (el.name === 'institution') {
            const hint = root.querySelector('#ga-equiv-hint');
            if (hint) hint.textContent = T.equivHint[d.institution] || '';
        }
        scheduleSave();
    }

    /* =================================================================
     * 14) EVENTS (delegated on #ga-portal)
     * ================================================================= */
    root.addEventListener('click', (e) => {
        const btn = e.target.closest('[data-action]');
        if (!btn || !root.contains(btn)) return;
        const app = account()?.app;
        switch (btn.dataset.action) {
            case 'auth-tab':
                ui.authTab = btn.dataset.tab;
                render(`#ga-tab-${ui.authTab}`);
                break;
            case 'signup-back':
                if (ui.signupStep === 3) {
                    // Leave verification: sign out of the unverified account. Back to sign-up step 2, or to Sign In if we came from there.
                    API.signOut().catch(() => {});
                    session.me = null;
                    if (ui.signup.fileObj) { ui.signupStep = 2; render('#ga-f-email'); }
                    else { Object.assign(ui, { authTab: 'signin', signupStep: 1 }); render('#ga-tab-signin'); }
                } else {
                    ui.signupStep = Math.max(1, ui.signupStep - 1);
                    render(ui.signupStep === 1 ? '#ga-f-firstName' : '#ga-f-email');
                }
                break;
            case 'nav':
                ui.view = btn.dataset.view === 'track' ? 'track' : 'apply';
                ui.navOpen = false;
                render('#ga-work-title');
                break;
            case 'toggle-nav': {
                ui.navOpen = !ui.navOpen;
                root.querySelector('#ga-nav')?.classList.toggle('is-open', ui.navOpen);
                btn.setAttribute('aria-expanded', String(ui.navOpen));
                btn.innerHTML = `${icon(ui.navOpen ? 'close' : 'menu')}<span class="ga-sr">${esc(T.menu)}</span>`;
                break;
            }
            case 'logout':
                logout();
                break;
            case 'resend':
                onResend(btn);
                break;
            case 'retry':
                boot();
                break;
            case 'prev':
                if (app && !app.submitted && app.step > 1) { app.step -= 1; persist(); render('#ga-step-title'); }
                break;
            case 'goto':
                goStep(Number(btn.dataset.step));
                break;
            case 'goto-nav': {   // sidebar sub-steps
                const n = Number(btn.dataset.step);
                const fromTrack = ui.view !== 'apply';
                ui.view = 'apply';
                ui.navOpen = false;
                if (fromTrack || (app && n === app.step)) render('#ga-step-title');
                if (app && n !== app.step) goStep(n);
                break;
            }
            case 'remove-extra':
                if (app && !app.submitted) removeExtra(btn, app);
                break;
            case 'wf-act':
                wfAction(btn);
                break;
            default:
                break;
        }
    });

    root.addEventListener('submit', (e) => {
        const form = e.target.closest('form[data-form]');
        if (!form) return;
        e.preventDefault();
        if (form.dataset.form.startsWith('wf-')) { wfSubmit(form); return; }
        const handlers = { signin: onSignIn, 'signup-id': onSignupId, 'signup-account': onSignupAccount, 'signup-otp': onOtp, wizard: onWizardSubmit };
        handlers[form.dataset.form]?.(form);
    });

    root.addEventListener('input', (e) => onFieldChange(e.target));
    root.addEventListener('change', (e) => {
        const el = e.target;
        if (el.matches('input[type="file"][data-wf-doc]')) { wfUpload(el); return; }
        if (el.matches('input[type="file"][data-upload]')) {
            handleFiles(el.dataset.upload, [...(el.files || [])], el.dataset.doc);
            el.value = '';
            return;
        }
        onFieldChange(el);
    });

    // Tabs: arrow / Home / End keys move between Sign In and Create Account.
    root.addEventListener('keydown', (e) => {
        if (!e.target.closest?.('[role="tab"]') || !['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(e.key)) return;
        e.preventDefault();
        if (e.key === 'Home') ui.authTab = 'signin';
        else if (e.key === 'End') ui.authTab = 'signup';
        else ui.authTab = ui.authTab === 'signin' ? 'signup' : 'signin';
        render(`#ga-tab-${ui.authTab}`);
    });

    // Drag & drop onto the OCR dropzones.
    const dropZone = (e) => {
        const z = e.target.closest?.('[data-drop]');
        return z && root.contains(z) && !z.classList.contains('is-scanning') ? z : null;
    };
    root.addEventListener('dragover', (e) => {
        const z = dropZone(e);
        if (!z) return;
        e.preventDefault();
        z.classList.add('is-drag');
    });
    root.addEventListener('dragleave', (e) => {
        const z = dropZone(e);
        if (z && !z.contains(e.relatedTarget)) z.classList.remove('is-drag');
    });
    root.addEventListener('drop', (e) => {
        const z = dropZone(e);
        if (!z) return;
        e.preventDefault();
        z.classList.remove('is-drag');
        handleFiles(z.dataset.drop, [...(e.dataTransfer?.files || [])].slice(0, 1));
    });

    // Track Order picks up a new stage or decision from Admissions without a reload.
    async function refreshStatus() {
        const acct = account();
        if (!acct?.app?.submitted || document.hidden) return;
        try {
            const app = await API.application();
            if (JSON.stringify(app.submitted) === JSON.stringify(acct.app.submitted)) return;
            acct.app.submitted = app.submitted;
            if (ui.view === 'track' && !ui.wfBusy && !root.contains(document.activeElement?.closest('[data-wf]') || null)) {
                if (app.submitted?.applicationId) await loadWf(app.submitted.applicationId);
                else render();
            }
        } catch (err) {
            if (err.status === 401) sessionEnded();
        }
    }
    setInterval(refreshStatus, CONFIG.trackRefreshMs);
    document.addEventListener('visibilitychange', () => { if (!document.hidden) refreshStatus(); });

    /* =================================================================
     * 15) BOOT — ask the server who is signed in
     * ================================================================= */
    async function boot() {
        root.innerHTML = `<p class="ga-loading">${esc(T.loading)}</p>`;
        const [config, me] = await Promise.allSettled([API.config(), API.me()]);
        session.codesInServerLog = Boolean(config.value?.codesInServerLog);
        if (me.status === 'rejected' && me.reason?.status !== 401) {
            root.innerHTML = `
                <div class="ga-card ga-empty" role="alert">
                    <span class="ga-empty-icon" aria-hidden="true">${icon('info')}</span>
                    <p>${esc(T.serverDown)}</p>
                    <button type="button" class="ga-btn ga-btn--primary" data-action="retry">${esc(T.retry)}</button>
                </div>`;
            return;
        }
        session.me = me.value || null;
        if (pending()) Object.assign(ui, { authTab: 'signup', signupStep: 3 });
        if (account()?.app?.submitted) ui.view = 'track';
        render();
    }
    boot();
})();
