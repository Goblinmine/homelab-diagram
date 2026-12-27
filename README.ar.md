[English](README.md) | [Tiếng Việt](README.vi.md) | [简体中文](README.zh.md) | [繁體中文](README.zh-Hant.md) | **العربية**

<div align="center">

# homelab-diagram

**رسوم تخطيطية لشبكة مختبرك المنزلي (homelab) تعرف ما هو منفذ المحوّل (switch)، وما هي شبكة VLAN، وما هي حاوية Proxmox (container).**

صِف مختبرك (أو دع الذكاء الاصطناعي يفعل ذلك)، ثم اضبط الرسم التخطيطي بدقة بالسحب والإفلات. يعمل في متصفحك وتبقى بياناتك معك.

<p>
  <img alt="Status: early preview" src="https://img.shields.io/badge/status-early%20preview-E8A33D?style=flat-square&labelColor=0f172a">
  <img alt=".NET 11" src="https://img.shields.io/badge/.NET-11-3b82f6?style=flat-square&logo=dotnet&labelColor=0f172a">
  <img alt="Windows, Linux, macOS" src="https://img.shields.io/badge/runs%20on-Windows%20%C2%B7%20Linux%20%C2%B7%20macOS-3b82f6?style=flat-square&labelColor=0f172a">
  <a href="LICENSE"><img alt="MIT license" src="https://img.shields.io/badge/license-MIT-3b82f6?style=flat-square&labelColor=0f172a"></a>
  <a href="https://github.com/Goblinmine/homelab-diagram/discussions"><img alt="Discussions" src="https://img.shields.io/github/discussions/Goblinmine/homelab-diagram?style=flat-square&labelColor=0f172a&color=3b82f6"></a>
  <a href="https://github.com/Goblinmine/homelab-diagram/stargazers"><img alt="GitHub stars" src="https://img.shields.io/github/stars/Goblinmine/homelab-diagram?style=flat-square&labelColor=0f172a&color=3b82f6"></a>
</p>

**[جرّبه عبر الإنترنت](https://goblinmine.github.io/homelab-diagram/)** · [معاينة الإصدار التالي](https://goblinmine.github.io/homelab-diagram/next/) · [البدء](#البدء) · [ثلاث طرق للوصول إلى رسمك التخطيطي](#ثلاث-طرق-للوصول-إلى-رسمك-التخطيطي) · [بياناتك](#بياناتك-تبقى-معك) · [خارطة الطريق](#خارطة-الطريق) · [استخدام المحرّر](https://github.com/Goblinmine/homelab-diagram/wiki) · [المساهمة](CONTRIBUTING.md)

<br>

<img src="docs/example.png" alt="رسم تخطيطي لمختبر منزلي أُنشئ بالمحرّر: الإنترنت، وموجّه مزوّد خدمة الإنترنت (ISP)، وجدار الحماية، ومحوّل بمنافذ VLAN، وأجهزة، وخادم Proxmox مع أجهزته الافتراضية وحاوياته" width="100%">

</div>

<br>

<h3 align="center">ثلاث طرق للوصول إلى رسمك التخطيطي</h3>

<table>
  <tr>
    <td align="center" width="33%">
      <b>يدويًا</b><br>
      <sub>اسحب المحوّلات والموجّهات (routers) والخوادم والأجهزة الافتراضية (VMs) من لوحة الأدوات، ووصّل المنافذ، وحدّد الشبكات وشبكات VLAN. تحدّد الكابلات مساراتها بنفسها.</sub>
    </td>
    <td align="center" width="33%">
      <b>بالذكاء الاصطناعي</b><br>
      <sub>يجري الذكاء الاصطناعي مقابلة معك حول مختبرك ويكتب ملف المشروع (يشرح له الملف <a href="CLAUDE.md"><code>CLAUDE.md</code></a> كيف يفعل ذلك). افتح الملف ليرتّب المحرّر كل شيء. أو <a href="#ربط-مساعد-ذكاء-اصطناعي-mcp">اربطه عبر MCP</a> وشاهده يبني الرسم التخطيطي في علامة تبويبك.</sub>
    </td>
    <td align="center" width="33%">
      <b>مما لديك</b><br>
      <sub>يقرأ <b>Open</b> ملف <code>inventory.yaml</code> قديمًا من النص البرمجي (script) الأصلي؛ ويقبل <b>Import device list</b> ملف CSV أو JSON ناتجًا عن فحص، أو عن عقود إيجار DHCP، أو عن جدول بيانات.</sub>
    </td>
  </tr>
</table>

<h3 align="center">مصمَّم للشبكات، لا للمربعات والأسهم فقط</h3>

<p align="center">
  للمحوّلات صفوف منافذ حقيقية مع شبكات كل منفذ. يدل سمك الخط على سرعة الاتصال، وتبدو اتصالات trunk مختلفة عن اتصالات access،<br>
  وتأخذ البطاقات لون شبكتها. يمكن لأي جهاز أن يضم عتادًا وأجهزة افتراضية وحاويات وتطبيقات ومجمّعات تخزين (storage pools) ومناطق مثل DMZ.
</p>

<p align="center">
  أضف <b>Patch panel</b> من مجموعة Network لتوصيل كابلين بكل مقبس (jack). اسحب من النصف العلوي لجهة المحوّل (S)
  ومن النصف السفلي لجهة الجهاز (D)، أو اعرض الجهتين في صفين منفصلين.<br>
  ضمن <b>Jack colours</b> اختر VLAN، أو لونًا مخصصًا للمقبس كله، أو جهة أمامية بلون مخصص وجهة خلفية بلون VLAN.
  عيّن الألوان المخصصة على منافذ S. تبقى ألوان الكابلات كما هي.
</p>

<p align="center">
  <img src="docs/editor.png" alt="المحرّر: لوحة الأدوات على اليسار، والرسم التخطيطي في الوسط، وجدول منافذ محوّل على اليمين" width="100%">
</p>

<h3 align="center">وثّق المختبر كله، لا الرف (rack) وحده</h3>

<p align="center">
  لعملاء Wi-Fi وأنفاق WireGuard وشبكات Tailscale وطاقة UPS ومهايئات powerline وتجميعات LACP (bonds) وعمليات إعادة توجيه المنافذ (port forwards) ومهام النسخ الاحتياطي نوع خط خاص بكل منها.<br>
  تسرد العناقيد (clusters) عُقَدها (nodes)؛ وتضم الغرف والرفوف والمواقع ما يُرسم بداخلها. وتحتفظ كل بطاقة بالملاحظات والروابط والوسوم والأرقام التسلسلية وتواريخ الضمان.<br>
  يسرد عرض <b>Inventory</b> كل جهاز وتطبيق مع عنوان IP والشبكة والموقع، مجمّعةً كما تشاء، مع لوحة تفاصيل لكل منها؛ اكتب أجهزتك هناك فيرتّبها الرسم التخطيطي ويوصّل كابلاتها. ويعدّل عناصر كثيرة دفعة واحدة، ويصدّر بصيغة CSV أو Markdown، وينبّه إلى عناوين IP المكرّرة والارتباطات غير الصالحة.
</p>

<h3 align="center">بنية حيث تفيد، وحرية حيث تريد</h3>

<p align="center">
  تذهب البطاقات إلى حيث تسحبها. وتنساب الأجهزة الافتراضية والحاويات في أعمدة داخل جهازها، فالحاوية رقم 40 لا تعني ترتيب الحاويات الـ39 الأخرى.<br>
  نقر مزدوج لإعادة التسمية، ونقر بزر الفأرة الأيمن للإجراءات، والنسخ واللصق، والتراجع عن كل شيء. تغطي الملاحظات والمساحات والقيم المخصصة ما لا تغطيه الأجزاء المضمَّنة.
</p>

<p align="center">
  <img src="docs/img/editing.png" alt="قائمة النقر بزر الفأرة الأيمن على بطاقة، فيها إعادة التسمية والتكرار والنسخ واللصق والحذف" width="520">
</p>

<h3 align="center">آمن للمشاركة</h3>

<p align="center">
  صدّر ملف PNG أو SVG بعد استبدال اسم النطاق الحقيقي وأسماء شبكات Wi-Fi لديك، جاهزًا للنشر في Reddit أو في wiki أو في توثيقك.
</p>

<p align="center">
  <img src="docs/img/export.png" alt="مربع حوار التصدير مع الصيغة والدقة وخيار إخفاء التفاصيل الخاصة" width="400">
</p>

<br>

## البدء

**في المتصفح:** افتح **[goblinmine.github.io/homelab-diagram](https://goblinmine.github.io/homelab-diagram/)**، وهو أحدث إصدار. لا حاجة إلى تثبيت أي شيء؛ يعمل كل شيء في متصفحك ويُحفظ رسمك التخطيطي هناك فقط، ولا يُحفظ على خادم أبدًا. يتطلب Chrome أو Edge 137، أو Firefox 131، أو Safari 18.4 (على iOS و iPadOS 18.4) أو إصدارًا أحدث منها؛ ويعرض المتصفح الأقدم ما ينقصه بدلًا من المحرّر.

**معاينة الإصدار التالي:** يُبنى [goblinmine.github.io/homelab-diagram/next](https://goblinmine.github.io/homelab-diagram/next/) من الفرع `main` بعد كل تغيير، لتجرّب ما هو قادم. قد تتعطل فيه بعض الأشياء. يحتفظ برسومه التخطيطية بمعزل عن الإصدار المنشور، ويمكنه فتح نسخة من رسومك التخطيطية عند أول تشغيل.

**على خادم الويب الخاص بك:** يتضمن كل [إصدار](https://github.com/Goblinmine/homelab-diagram/releases) المحرّر في صورة موقع ثابت (static site)، هو الملف `homelab-diagram-vX.Y.Z-web.zip`. يمكن لأي خادم ويب استضافته؛ ويشرح الملف `README.txt` بداخله كيفية تقديمه ضمن مسار فرعي (sub-path).

**باستخدام Docker:** على NAS أو Pi أو أي مضيف Docker، راجع [الاستضافة الذاتية باستخدام Docker](#الاستضافة-الذاتية-باستخدام-docker) أدناه.

**على حاسوبك:** نزّل الملف المضغوط (zip) الخاص بنظامك من [أحدث إصدار](https://github.com/Goblinmine/homelab-diagram/releases/latest)، وفك ضغطه، وشغّل النص البرمجي الموجود بداخله. لا حاجة إلى تثبيت أي شيء، ولا حاجة إلى &lrm;.NET.

| النظام | الملف المضغوط | التشغيل |
|---|---|---|
| Windows | `homelab-diagram-vX.Y.Z-win-x64.zip` | انقر نقرًا مزدوجًا على `start.bat` |
| macOS بمعالج Apple silicon (M1 وما بعده) | &lrm;`…-osx-arm64.zip` | انقر نقرًا مزدوجًا على `start.command` |
| macOS بمعالج Intel | &lrm;`…-osx-x64.zip` | انقر نقرًا مزدوجًا على `start.command` |
| Linux | &lrm;`…-linux-x64.zip`، أو &lrm;`…-linux-arm64.zip` (Raspberry Pi OS 64 بت، ARM) | &lrm;`./start.sh` في الطرفية (terminal) |

يبدأ خادم محلي صغير على `http://127.0.0.1:4780`&lrm; ويفتح المحرّر في متصفحك. انقر **Load example lab** لترى كيف يُبنى رسم تخطيطي مكتمل، أو **Start with a list of your devices** لتكتب مختبرك بنفسك، أو ابدأ برسم تخطيطي فارغ. وعند إغلاق علامة التبويب يتوقف الخادم من تلقاء نفسه بعد نحو 10 ثوانٍ.

التطبيق غير موقَّع بشهادة، لذلك يسأل Windows و macOS مرة واحدة عند أول تشغيل. **Windows** (رسالة «Windows protected your PC»): انقر **More info** → **Run anyway**. يرفض **macOS** تشغيل `start.command` في المرة الأولى: في macOS 15 والإصدارات الأحدث انقر **Done**، ثم **System Settings → Privacy & Security → Open Anyway**؛ وفي الإصدارات الأقدم انقر بزر الفأرة الأيمن على `start.command` → **Open**. ويحتوي الملف `README.txt` الموجود في الملف المضغوط على التفاصيل.

**من الكود المصدري،** باستخدام [&lrm;.NET 11 SDK](https://dotnet.microsoft.com/download):

```bash
git clone https://github.com/Goblinmine/homelab-diagram.git
cd homelab-diagram
dotnet run --project src/HomelabDiagram.Server
```

**الخيارات** (بعد النص البرمجي للتشغيل، أو بعد `--` مع `dotnet run`): يستخدم &lrm;`--port 5000`&lrm; منفذًا ثابتًا، ولا يفتح &lrm;`--no-browser` المتصفح. يشغّله &lrm;`--hosted --port 8080`&lrm; خادمًا لشبكتك المحلية (LAN): يستمع على جميع العناوين ويواصل العمل عند إغلاق علامات التبويب، وتفتحه الأجهزة الأخرى على `http://<server>:8080`&lrm;. عبر `http://`&lrm; العادي لا يسمح المتصفح للمحرّر بقراءة الحافظة ولا بعرض مربع حوار الحفظ؛ أما خلف وكيل عكسي (reverse proxy) يعمل بـ HTTPS فيسمح بذلك (راجع [الاستضافة الذاتية باستخدام Docker](#الاستضافة-الذاتية-باستخدام-docker)).

شرح العمل في المحرّر (إضافة الأجهزة، وتوصيل المنافذ، واختصارات لوحة المفاتيح) موجود في **[استخدام المحرّر](https://github.com/Goblinmine/homelab-diagram/wiki)**. وفي التطبيق، اضغط <kbd>?</kbd> لعرض نظرة عامة على لوحة المفاتيح.

### الاستضافة الذاتية باستخدام Docker

تتوفر الإصدارات اللاحقة للإصدار v0.3.0 أيضًا في صورة Docker لـ `linux/amd64`&lrm; و `linux/arm64`&lrm; (جهاز Raspberry Pi بنظام تشغيل 64 بت): `ghcr.io/goblinmine/homelab-diagram`. وهي تقدّم المحرّر على المنفذ 8080:

```bash
docker run -d --name homelab-diagram -p 8080:8080 --restart unless-stopped ghcr.io/goblinmine/homelab-diagram:latest
```

ثم افتح `http://<your-server>:8080`&lrm;. ومع Docker Compose، في ملف `compose.yaml` (أو في حزمة الخدمات (stack) الموجودة لديك):

```yaml
services:
  homelab-diagram:
    image: ghcr.io/goblinmine/homelab-diagram:latest
    ports:
      - "8080:8080"   # another port on the host: "9000:8080"
    restart: unless-stopped
```

**التحديث:** `docker compose pull && docker compose up -d`، أو `docker pull ghcr.io/goblinmine/homelab-diagram:latest` ثم إنشاء الحاوية من جديد. وبدلًا من `latest` يمكنك تحديد إصدار بعينه (`X.Y.Z`) أو متابعة إصلاحات إصدار ثانوي (`X.Y`).

**تبقى رسومك التخطيطية في كل متصفح.** لا يفعل الخادم سوى تقديم المحرّر: فهو لا يخزّن شيئًا، ولا توجد فيه حسابات، ولا يحتاج إلى وحدة تخزين (volume). تُحفظ الرسوم التخطيطية لكل زائر تلقائيًا في متصفحه هو وفي ملفات &lrm;`.homelab.json` التي يحفظها، لذا انسخ هذه الملفات احتياطيًا، لا الحاوية. ولكل عنوان حفظه التلقائي الخاص: قبل أن تنتقل من `http://nas:8080`&lrm; إلى `https://diagram.example.com`، احفظ رسمك التخطيطي في ملف وافتحه هناك. وتعمل الحاوية بمستخدم غير جذر (non-root) وكذلك مع &lrm;`--read-only`.

**الوكلاء العكسيون و HTTPS:** ضعه خلف Caddy أو Traefik أو nginx أو Nginx Proxy Manager مثل أي تطبيق ويب، مع توجيهه إلى المنفذ 8080؛ ولا شيء يحتاج إلى ضبط داخل الحاوية عند جذر نطاق (أو نطاق فرعي) مثل `https://diagram.example.com/`&lrm;. ولمسار فرعي (`https://example.com/diagram/`&lrm;) اضبط `HOMELAB_BASE_PATH=/diagram`؛ ويعمل ذلك سواء مرّر الوكيل البادئة أم أزالها. ويعمل `http://`&lrm; العادي من الأجهزة الأخرى أيضًا، مع أمرين لا يسمح بهما المتصفح إلا عبر HTTPS (أو على الخادم نفسه باسم `localhost`): لا يستطيع **Open project from clipboard** قراءة الحافظة (احفظ JSON في ملف وافتحه)، وينزّل Chrome و Edge الملفات المحفوظة بدلًا من أن يسألا عن مكان وضعها.

### ربط مساعد ذكاء اصطناعي (MCP)

يمكن لمساعد ذكاء اصطناعي مثل Claude Code العمل على الرسم التخطيطي المفتوح في علامة تبويب المحرّر لديك عبر MCP (Model Context Protocol). يسألك عن مختبرك ويضيف الشبكات والأجهزة والأجهزة الافتراضية والكابلات واتصالات Wi-Fi وأنت تشاهد؛ وتسحب أنت البطاقات لترتيبها أثناء ذلك. ويمكنه أيضًا قراءة الرسم التخطيطي، والعثور على البطاقات، وسرد مشكلاته، والنظر إلى صورة له.

يتطلب هذا خادم المحرّر نفسه: الإصدار الذي تنزّله، أو Docker، أو `dotnet run`. ولا خادم في الإصدار المتاح عبر الإنترنت، لذا لا يتوفر فيه MCP.

**مع Claude Code:** شغّل المحرّر، ثم نفّذ مرة واحدة:

```bash
claude mcp add --transport http homelab-diagram http://127.0.0.1:4780/mcp
```

أضف &lrm;`--scope user` لتفعيله في كل مجلد، لا في المجلد الذي تشغّله فيه فقط. ثم شغّل Claude Code وقل *«ساعدني في إنشاء رسم تخطيطي لمختبري المنزلي»*. يعرض **Connect an assistant** في شريط الحالة بالمحرّر الأمر مع عنوان محرّرك وزر **Copy**. وعندما يكون المنفذ 4780 مشغولًا يستخدم الخادم منفذًا آخر ويطبع عنوان MCP الخاص به عند بدء التشغيل؛ شغّله بمنفذ ثابت (&lrm;`--port 4790`&lrm;) إن أردت أن يبقى العنوان كما هو.

أما **Claude Desktop** وسائر العملاء (clients) الذين يشغّلون برنامجًا بدلًا من الاتصال عبر HTTP، فللخادم وضع جسر (bridge mode) لهم. في `claude_desktop_config.json`:

```json
{
  "mcpServers": {
    "homelab-diagram": {
      "command": "/full/path/to/homelab-diagram/HomelabDiagram.Server",
      "args": ["--mcp-stdio", "--url", "http://127.0.0.1:4780/mcp"]
    }
  }
}
```

الأمر هو الخادم الموجود في المجلد الذي فككت ضغطه (على Windows هو `HomelabDiagram.Server.exe`، مع `\\` بين المجلدات)؛ ويعرض **Connect an assistant** هذا الإدخال مع المسار الحقيقي لتنسخه. وفي Claude Desktop يُفتح الملف من **Settings → Developer → Edit Config** (على macOS: &lrm;`~/Library/Application Support/Claude/`&lrm;، وعلى Windows: &lrm;`%APPDATA%\Claude\`&lrm;، وعلى Linux: &lrm;`~/.config/Claude/`&lrm;)؛ أبقِ الخوادم المدرجة هناك أصلًا، ثم أغلق Claude Desktop تمامًا وشغّله من جديد. لا يفعل الجسر سوى تمرير الاستدعاءات: شغّل المحرّر كالمعتاد وأبقِ علامة تبويبه مفتوحة.

**تبقى أنت المتحكم.** عندما يستخدم المساعد الرسم التخطيطي أول مرة، تسأل علامة التبويب: **Allow an AI assistant?**&lrm; وبعد **Allow** يعرض شريط الحالة **Assistant connected** مع **Disconnect**؛ وتنهي إعادة تحميل علامة التبويب أو إغلاقها الاتصال أيضًا. وكل تغيير يجريه المساعد هو خطوة تراجع واحدة («Assistant: add device nas»)، مع **Undo** في شريط الحالة و <kbd>Ctrl</kbd>+<kbd>Z</kbd>. وإذا لم تكن هناك علامة تبويب مفتوحة للمحرّر، يُطلب من المساعد أن يطلب منك فتح المحرّر؛ ولا يُبقي MCP الخادم المحلي قيد التشغيل، فهو يتوقف مع ذلك عند إغلاق علامة التبويب. وللمزيد راجع [استخدام المحرّر](https://github.com/Goblinmine/homelab-diagram/wiki/AI-assistant).

**على خادم مستضاف (hosted) أو Docker،** يكون MCP متوقفًا ما لم تضع رمز وصول (token) من 16 حرفًا على الأقل (يولّد `openssl rand -hex 24`&lrm; واحدًا) في `HOMELAB_MCP_TOKEN`:

```bash
docker run -d --name homelab-diagram -p 8080:8080 -e HOMELAB_MCP_TOKEN=paste-your-token-here --restart unless-stopped ghcr.io/goblinmine/homelab-diagram:latest
```

ومع Compose، ضع `HOMELAB_MCP_TOKEN: "<your token>"`&lrm; تحت `environment:`&lrm;. عندها يقول السجل (log) `MCP at /mcp with the token`. يرسل العملاء رمز الوصول في ترويسة (header): `claude mcp add --transport http homelab-diagram https://diagram.example.com/mcp --header "Authorization: Bearer <your token>"`&lrm;؛ وفي Claude Desktop يكون &lrm;`--url` هو عنوان الخادم، ويوضع &lrm;`"env": { "HOMELAB_MCP_TOKEN": "<your token>" }`&lrm; بجانب `args`. يُدخل كل متصفح رمز الوصول مرة واحدة في **Connect an assistant** قبل أن تقبل علامة تبويبه الاستدعاءات. ورمز الوصول واحد لكل من يملكه، لذا فهذا مخصص لخادم تستخدمه وحدك أو تشاركه مع أشخاص تثق بهم. وخلف وكيل عكسي تتحدث علامة التبويب إلى الخادم عبر WebSocket: يمرّره Caddy و Traefik، وفي Nginx Proxy Manager فعّل **Websockets Support**.

### التصدير من نص برمجي

يمكن للخادم تحويل ملف مشروع إلى صورة دون متصفح. **هذا الخيار متوقف افتراضيًا،** لأن الرسم التخطيطي يُرسل عندها إلى الخادم. لتشغيله، ابدأ الخادم مع `HOMELAB_EXPORT_API=true` (في Docker: &lrm;`-e HOMELAB_EXPORT_API=true`، أو تحت `environment:`&lrm; في Compose). بعد ذلك:

```bash
curl --fail-with-body --data-binary @lab.homelab.json "http://nas:8080/api/export" -o lab.png
```

| الخيار | |
|---|---|
| `format` | `png` (الافتراضي) أو `svg` |
| `scale` | لصيغة PNG فقط: من &lrm;`0.1`&lrm; إلى `8`، والافتراضي &lrm;`1.6`&lrm; |
| `redacted` | `true` (الافتراضي) يخفي التفاصيل الخاصة كما يفعل تصدير المحرّر؛ و `false` يعرضها |

على سبيل المثال &lrm;`/api/export?format=svg&redacted=false`. يرسم الخادم الصورة في الذاكرة، ولا يخزّن شيئًا، وينزّل الأيقونات التي يذكرها الملف دون أن يتضمنها. وما اضطر إلى استبعاده يرد في ترويسة `X-Export-Warning` الخاصة بالرد. ويمكن أيضًا استخدام ملف `inventory.yaml` قديم. يمكن أن يحتوي الملف على ما يصل إلى 3000 بطاقة وعنصر، و3000 اتصال، وتُوقَف الصورة التي يستغرق رسمها أكثر من 30 ثانية.

لا يوجد تسجيل دخول: يمكن لأي شخص يصل إلى الخادم استخدامه، لذا لا تشغّله إلا في شبكتك الخاصة. وعبر `http://`&lrm; العادي ينتقل الملف دون تشفير.

## بياناتك تبقى معك

- يعمل المحرّر في متصفحك، وكذلك في الإصدار المتاح عبر الإنترنت. يُحفظ رسمك التخطيطي تلقائيًا في المتصفح وفي ملفات &lrm;`.homelab.json` التي تحفظها؛ ولا يُرفع إلى أي مكان.
- لا يقدّم خادم الإصدار المحلي التطبيق إلا على &lrm;`127.0.0.1`&lrm; (ما لم تشغّله بـ &lrm;`--hosted`) ويتوقف عند إغلاق علامة التبويب. أما صورة Docker فتقدّمه إلى شبكتك وتواصل العمل؛ وهي لا تخزّن شيئًا أيضًا، وتبقى الرسوم التخطيطية في متصفح كل زائر.
- لا شيء يرسل رسمًا تخطيطيًا إلى الخادم ما لم تشغّل [واجهة API للتصدير (export API)](#التصدير-من-نص-برمجي)، وهي متوقفة افتراضيًا. عندها يتلقى الخادم الملفات التي ترسلها إليه نصوصك البرمجية، ولا يخزّن أيًّا منها.
- الطلبات الخارجية الوحيدة هي أيقونات الخدمات، وتُجلب من شبكة توصيل المحتوى (CDN) الخاصة بـ [dashboard-icons](https://github.com/homarr-labs/dashboard-icons) عند اختيارك لها. وتُخزَّن بعد ذلك في ملف مشروعك.
- يمكن للتصدير إخفاء نطاقك وأسماء شبكات Wi-Fi لديك (مفعّل افتراضيًا).
- لا يرى مساعد الذكاء الاصطناعي المتصل عبر MCP شيئًا حتى تنقر **Allow** في علامة تبويب المحرّر. وبعد ذلك يذهب ما يقرؤه (الرسم التخطيطي كما هو، بأسمائه وعناوينه الحقيقية) إلى مزوّد ذلك المساعد، كما يحدث مع أي شيء تكتبه في محادثته. أما المحرّر نفسه فلا يرسله إلى أي مكان: يتحدث برنامج المساعد إلى خادمك، والخادم يمرّر كل استدعاء إلى علامة تبويبك. ويبقى الرسم التخطيطي في متصفحك وملفاتك كما كان من قبل.

## خارطة الطريق

الميزات المخطط لها والمشكلات المعروفة موجودة في [المشكلات (issues)](https://github.com/Goblinmine/homelab-diagram/issues).

تبدأ الأفكار والملاحظات في [النقاشات (Discussions)](https://github.com/Goblinmine/homelab-diagram/discussions)؛ وبعد الاتفاق عليها تتحوّل الأفكار إلى مشكلات (issues). يُناقَش شعار المشروع واسمه في &lrm;[#10](https://github.com/Goblinmine/homelab-diagram/discussions/10). عثرت على خطأ برمجي (bug)؟ افتح مشكلة مع خطوات إعادة إنتاجه.

لا يزال النص البرمجي الأصلي بلغة Python (`build.py` + `inventory.yaml`) متاحًا على الفرع [`legacy`](https://github.com/Goblinmine/homelab-diagram/tree/legacy).

<details>
<summary><b>التطوير</b></summary>
<br>

```bash
dotnet test                                        # all tests
dotnet run --project src/HomelabDiagram.Server -- --port 4799 --no-browser
scripts/publish.sh linux-x64                       # → dist/homelab-diagram-v<version>-linux-x64.zip
docker buildx build -t homelab-diagram .           # the Docker image (BuildKit), then: docker run -p 8080:8080 homelab-diagram
```

يوجد في [CONTRIBUTING.md](CONTRIBUTING.md) شرح لتنظيم الكود وقواعد التغييرات وكيفية إضافة ترجمة.

</details>

الترجمات مولَّدة جزئيًا بالذكاء الاصطناعي؛ [التصحيحات مرحَّب بها](CONTRIBUTING.md#translations).

## الخلفية

بدأ هذا المشروع نصًّا برمجيًا وراء الرسم التخطيطي لشبكة مختبري المنزلي الخاص، الذي نشرته على r/homelab. وقد بُني بالتعاون مع Claude في Claude Code. وبعد أن لاقى المنشور اهتمامًا كبيرًا، أصبح النص البرمجي هذا المحرّر، لتعمل المختبرات الأخرى دون تعديل الكود.

## الترخيص

يخضع الكود والأيقونات المضمَّنة لترخيص MIT، انظر [LICENSE](LICENSE).

- تأتي أيقونات الخدمات من [homarr-labs/dashboard-icons](https://github.com/homarr-labs/dashboard-icons) وتُنزَّل عند الطلب. وتعود الشعارات إلى مشاريعها.
- الخطان [Fira Sans و Fira Code](https://github.com/mozilla/Fira) مضمَّنان بموجب SIL Open Font License (التراخيص في `src/HomelabDiagram.App/wwwroot/fonts/`&lrm;).
- ترسم واجهة API للتصدير ملفات PNG باستخدام [SkiaSharp و HarfBuzzSharp](https://github.com/mono/SkiaSharp) و [Svg.Skia](https://github.com/wieslawsoltes/Svg.Skia) (MIT).
