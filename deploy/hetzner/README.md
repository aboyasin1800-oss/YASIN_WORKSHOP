# حزمة نشر Hetzner

هذه الحزمة مراجعة وتشغيل لاحق فقط. لا تنفذ النشر ولا تغير قاعدة أو جلسة أو DNS.

## الحدود

- SQL Server وAPI وWhatsApp لا تنشر منافذها إلى المضيف.
- المنافذ العامة فقط 80 و443 عبر Caddy.
- API في وضع WhatsApp External ولا يشغل Node تابعًا له.
- Database startup actions معطلة افتراضيًا في الإنتاج.
- لا توجد أسرار حقيقية في هذه الحزمة؛ استخدم `.env.production.example` كقائمة أسماء.

## قبل أي تشغيل بعد موافقة المالك

1. نسخ `.env.production.example` إلى ملف بيئة آمن خارج المستودع.
2. تعيين DOMAIN وTLS وSQL وWhatsApp وGemini secrets خارج Git.
3. إنشاء SQL login التطبيق فقط بعد Restore وإثبات الهوية.
4. تشغيل `docker compose -f deploy/hetzner/docker-compose.production.yml config` للمراجعة فقط.

## التخزين الدائم

- SQL: named volume منفصل للبيانات والنسخ الاحتياطية.
- WhatsApp: auth وstate وbrowser cache في named volume منفصل.
- Gemini/DataProtection: volume app-data.
- Statements: volume statements.
- Caddy: volumes للشهادات والإعداد.
