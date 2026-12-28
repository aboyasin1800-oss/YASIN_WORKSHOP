# خطة تفعيل آمنة على Hetzner — لا تنفذ الآن

تعتمد خطة التفعيل على نشر Docker المعتمد حاليًا في deploy/hetzner/docker-compose.production.yml.

## قبل التفعيل

1. خزّن SHA256SUMS.txt وصمّم نافذة صيانة قصيرة.
2. تحقّق من بصمة الحزمة قبل فكها.
3. أنشئ نسخة من service/app image الحالي؛ لا تنسخ التطبيق فوق النسخة القديمة قبل التحقق.
4. أكد أن DatabaseStartup.ApplyMigrations=false وEnsureMessageTemplates=false في بيئة الإنتاج.
5. لا تنفذ Migration أو Seed أو تنظيف بيانات.

## التفعيل المفضل عبر Docker

1. حمّل الحزمة إلى مسار staging خارج الجذر الحالي للخادم.
2. افحص تطبيق patch على نسخة المصدر:

`git apply --check customer-advance-payment.patch`

3. إذا نجح، طبّق فقط patch ملفات Backend من review/customer-advance-payment.patch.
4. راجع أن الملفات الثلاثة البرمجية هي فقط:
   - src/YasinWorkshop.Api/Security/CustomerPaymentService.cs
   - src/YasinWorkshop.Api/Security/MessagingAutomationService.cs
   - src/YasinWorkshop.Api/Api/CustomerOperationalEndpoints.cs
5. ابقَ .env.production وappsettings الخاصة بالخادم كما هي؛ الحزمة لا تحتوي appsettings.
6. أنشئ Docker image جديد لـ api فقط من نفس Docker context المعتمد:

`docker compose -f deploy/hetzner/docker-compose.production.yml build api`

7. شغّل api فقط:

`docker compose -f deploy/hetzner/docker-compose.production.yml up -d --no-deps api`

لا تؤجر إعادة تشغيل WhatsApp أو SQL أو Caddy أو تغييرات DNS.

## التحقق بعد التفعيل

- افحص docker healthcheck داخل خدمة api: `/health`.
- افحص الاتصال العام عبر https://workshop.yasin-systems.com/health بدون كتابة بيانات.
- راقب سجلات api قبل أي طلب كتابة.
- لا تنفذ دفعات تجريبية على قاعدة الإنتاج.
- تحقق من `/api/identity` أو endpoint الصحة المعتمد لديك دون تغيير بيانات.

## توقف آمن

توقف عند فشل healthcheck أو تغير بيئة الاتصال أو ظهور Migration أو تغيير القالب أو WhatsApp.
