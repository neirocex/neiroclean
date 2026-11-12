"""NeiroClean: выдача программы и активация через подписку на основной канал.
- /start neiroclean -> проверка подписки -> ссылка-заявка в закрытый канал
- /start act_<код>  -> активация программы на компьютере (1 ПК бесплатно, 3 в Pro)
- веб-сервис для программы: /nc/start, /nc/poll, /nc/refresh, /nc/pubkey"""
import asyncio, base64, html, json, logging, os, secrets, sqlite3, time

from aiohttp import web
from aiogram import F
from aiogram.filters import Command, CommandStart
from aiogram.types import (BotCommand, BotCommandScopeChat, CallbackQuery, ChatJoinRequest, InlineKeyboardMarkup,
                           InlineKeyboardButton as B, Message)
from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.asymmetric import ec

BASE = os.path.dirname(os.path.abspath(__file__))
CFG_PATH = os.path.join(BASE, "neiroclean_gate.json")
KEY_PATH = os.path.join(BASE, "neiroclean_key.pem")
MAIN = os.environ.get("NC_MAIN_CHANNEL") or os.environ.get("CHANNEL", "")
PORT = int(os.environ.get("NC_PORT", "8787"))
log = logging.getLogger("neiroclean")  # не logging.info(): иначе ломается формат логов основного бота
LIMIT = {"free": 1, "pro": 3}
MOVES_PER_30D = 3
CODE_TTL = 15 * 60
TOKEN_TTL = 3 * 24 * 3600          # без интернета программа работает 3 дня

db = sqlite3.connect(os.path.join(BASE, "neiroclean.db"), check_same_thread=False)
db.row_factory = sqlite3.Row
db.executescript("""
CREATE TABLE IF NOT EXISTS nc(user_id INTEGER PRIMARY KEY, started INTEGER, approved INTEGER);
CREATE TABLE IF NOT EXISTS act(code TEXT PRIMARY KEY, device TEXT, name TEXT, ver TEXT, created INTEGER, uid INTEGER, token TEXT, denied TEXT);
CREATE TABLE IF NOT EXISTS dev(uid INTEGER, device TEXT, name TEXT, added INTEGER, last INTEGER, PRIMARY KEY(uid, device));
CREATE TABLE IF NOT EXISTS moves(uid INTEGER, ts INTEGER);
CREATE TABLE IF NOT EXISTS pro(uid INTEGER PRIMARY KEY, since INTEGER);
CREATE TABLE IF NOT EXISTS names(uid INTEGER PRIMARY KEY, name TEXT, sub INTEGER, checked INTEGER);
""")
db.commit()


def q(sql, *a): return db.execute(sql, a).fetchall()
def q1(sql, *a): return db.execute(sql, a).fetchone()
def x(sql, *a): db.execute(sql, a); db.commit()


def cfg() -> dict:
    try:
        with open(CFG_PATH, encoding="utf-8") as f:
            return json.load(f)
    except Exception:
        return {}


def save_cfg(d: dict):
    with open(CFG_PATH, "w", encoding="utf-8") as f:
        json.dump(d, f, ensure_ascii=False, indent=1)


def mark(uid: int, field: str):
    x("INSERT OR IGNORE INTO nc(user_id) VALUES(?)", uid)
    x(f"UPDATE nc SET {field}=COALESCE({field}, ?) WHERE user_id=?", int(time.time()), uid)


# ---------- ключ подписи (создаётся один раз на сервере, никуда не передаётся) ----------
def load_key():
    if not os.path.exists(KEY_PATH):
        k = ec.generate_private_key(ec.SECP256R1())
        with open(KEY_PATH, "wb") as f:
            f.write(k.private_bytes(serialization.Encoding.PEM, serialization.PrivateFormat.PKCS8,
                                    serialization.NoEncryption()))
        os.chmod(KEY_PATH, 0o600)
    with open(KEY_PATH, "rb") as f:
        return serialization.load_pem_private_key(f.read(), None)


KEY = load_key()
PUB_PEM = KEY.public_key().public_bytes(serialization.Encoding.PEM,
                                        serialization.PublicFormat.SubjectPublicKeyInfo).decode()


def b64(b: bytes) -> str: return base64.urlsafe_b64encode(b).rstrip(b"=").decode()
def unb64(s: str) -> bytes: return base64.urlsafe_b64decode(s + "=" * (-len(s) % 4))


def make_token(uid: int, device: str, tier: str, name: str) -> str:
    now = int(time.time())
    payload = json.dumps({"u": uid, "d": device, "t": tier, "n": name, "iat": now, "exp": now + TOKEN_TTL},
                         ensure_ascii=False, separators=(",", ":")).encode()
    sig = KEY.sign(payload, ec.ECDSA(hashes.SHA256()))
    return b64(payload) + "." + b64(sig)


def read_token(tok: str) -> dict | None:
    try:
        p, s = tok.split(".")
        payload = unb64(p)
        KEY.public_key().verify(unb64(s), payload, ec.ECDSA(hashes.SHA256()))
        return json.loads(payload)
    except Exception:
        return None


def tier_of(uid: int) -> str:
    return "pro" if q1("SELECT 1 FROM pro WHERE uid=?", uid) else "free"


def main_url() -> str:
    return f"https://t.me/{MAIN.lstrip('@')}"


def sub_kb(cb: str = "nc:check") -> InlineKeyboardMarkup:
    return InlineKeyboardMarkup(inline_keyboard=[
        [B(text="📢 Подписаться на Нейроцех", url=main_url())],
        [B(text="✅ Я подписался", callback_data=cb)],
    ])


def setup(dp, bot, admins):
    me = {}

    async def is_sub(uid: int) -> bool:
        if uid in admins:
            return True
        try:
            m = await bot.get_chat_member(MAIN, uid)
            return str(getattr(m.status, "value", m.status)) in {"creator", "administrator", "member", "restricted"}
        except Exception:
            log.exception("get_chat_member")
            return False

    # ================= Выдача программы =================
    async def invite_link():
        c = cfg()
        if not c.get("private_id"):
            return None
        if not c.get("link"):
            link = await bot.create_chat_invite_link(c["private_id"], name="NeiroClean", creates_join_request=True)
            c["link"] = link.invite_link
            save_cfg(c)
        return c["link"]

    async def give(chat_id: int, uid: int):
        c = cfg()
        try:
            await bot.approve_chat_join_request(c["private_id"], uid)
            mark(uid, "approved")
            await bot.send_message(chat_id, "🎉 Готово! Ты в закрытом канале NeiroClean — программа и обновления там.")
            return
        except Exception:
            pass
        link = await invite_link()
        if not link:
            await bot.send_message(chat_id, "Канал с программой ещё настраивается — загляни чуть позже 🙏")
            return
        await bot.send_message(
            chat_id,
            "🔥 Подписка есть! Вот вход в закрытый канал <b>NeiroClean</b> — там программа "
            "и все обновления. Нажми кнопку и отправь заявку — бот одобрит её автоматически.",
            reply_markup=InlineKeyboardMarkup(inline_keyboard=[[B(text="🧹 Открыть канал NeiroClean", url=link)]]),
        )

    async def on_start(m: Message):
        mark(m.from_user.id, "started")
        if await is_sub(m.from_user.id):
            await give(m.chat.id, m.from_user.id)
        else:
            await m.answer(
                "🧹 <b>NeiroClean</b> — анализ диска и безопасная чистка Windows.\n\n"
                "Программа бесплатная для подписчиков канала <b>Нейроцех</b>. "
                "Подпишись и нажми «Я подписался» 👇",
                reply_markup=sub_kb(),
            )

    async def on_check(c: CallbackQuery):
        if await is_sub(c.from_user.id):
            await c.answer("Подписка есть ✅")
            await give(c.message.chat.id, c.from_user.id)
        else:
            await c.answer("Пока не вижу подписки. Подпишись и нажми ещё раз 🙂", show_alert=True)

    async def on_join(r: ChatJoinRequest):
        c = cfg()
        if r.chat.id != c.get("private_id"):
            return
        uid = r.from_user.id
        chat = getattr(r, "user_chat_id", None) or uid
        if await is_sub(uid):
            await r.approve()
            mark(uid, "approved")
            try:
                await bot.send_message(chat, "🎉 Добро пожаловать в NeiroClean! Программа — в закреплённом сообщении канала.")
            except Exception:
                pass
        else:
            try:
                await bot.send_message(
                    chat,
                    "Чтобы попасть в канал NeiroClean, нужна подписка на основной канал <b>Нейроцех</b>. "
                    "Подпишись и нажми «Я подписался» — заявку одобрю сразу 👇",
                    reply_markup=sub_kb(),
                )
            except Exception:
                pass

    async def on_here(m: Message):
        c = cfg()
        c.update({"private_id": m.chat.id})
        c.pop("link", None)
        save_cfg(c)
        try:
            await m.delete()
        except Exception:
            pass
        for a in admins:
            try:
                await bot.send_message(a, f"✅ Закрытый канал «{m.chat.title}» подключён к выдаче NeiroClean.\n"
                                          f"Ссылка для поста: https://t.me/{me.get('u', 'bot')}?start=neiroclean")
            except Exception:
                pass

    # ================= Активация программы =================
    def moves_left(uid: int) -> int:
        n = q1("SELECT COUNT(*) FROM moves WHERE uid=? AND ts>?", uid, int(time.time()) - 30 * 86400)[0]
        return max(0, MOVES_PER_30D - n)

    def approve_code(code: str, uid: int, display: str):
        a = q1("SELECT * FROM act WHERE code=?", code)
        now = int(time.time())
        x("INSERT OR IGNORE INTO dev VALUES(?,?,?,?,?)", uid, a["device"], a["name"], now, now)
        x("UPDATE dev SET last=?, name=? WHERE uid=? AND device=?", now, a["name"], uid, a["device"])
        x("UPDATE act SET uid=?, token=? WHERE code=?", uid, make_token(uid, a["device"], tier_of(uid), display), code)

    def display_name(u) -> str:
        return ("@" + u.username) if u.username else (u.first_name or str(u.id))

    async def activate(chat_id: int, user, code: str):
        uid = user.id
        x("INSERT OR REPLACE INTO names(uid, name, sub, checked) VALUES(?,?,(SELECT sub FROM names WHERE uid=?),(SELECT checked FROM names WHERE uid=?))",
          uid, display_name(user), uid, uid)
        a = q1("SELECT * FROM act WHERE code=?", code)
        if not a or time.time() - a["created"] > CODE_TTL:
            await bot.send_message(chat_id, "⌛ Код устарел. Нажми «Войти через Telegram» в программе ещё раз.")
            return
        if not await is_sub(uid):
            await bot.send_message(
                chat_id,
                "🧹 Чистка в NeiroClean бесплатна для подписчиков канала <b>Нейроцех</b>.\n"
                "Подпишись и нажми «Я подписался» 👇",
                reply_markup=sub_kb(f"nc:a:{code}"),
            )
            return
        tier = tier_of(uid)
        devs = q("SELECT * FROM dev WHERE uid=? ORDER BY last DESC", uid)
        known = any(d["device"] == a["device"] for d in devs)
        if known or len(devs) < LIMIT[tier]:
            approve_code(code, uid, display_name(user))
            await bot.send_message(chat_id, f"✅ NeiroClean активирован на компьютере <b>{a['name']}</b>.\n"
                                            f"Возвращайся в программу — всё уже работает.")
            return
        # Лимит: предлагаем перенести
        left = moves_left(uid)
        if left == 0:
            await bot.send_message(chat_id, "⛔ Лимит переносов на другой компьютер — 3 за 30 дней. "
                                            "Попробуй позже или напиши в комментарии канала NeiroClean.")
            return
        old = devs[-1] if tier == "pro" else devs[0]
        kb = InlineKeyboardMarkup(inline_keyboard=[
            [B(text=f"🔁 Перенести с «{old['name']}» на «{a['name']}»", callback_data=f"nc:mv:{code}:{old['device'][:16]}")],
        ])
        limit_text = "1 компьютер" if tier == "free" else f"{LIMIT[tier]} компьютера"
        await bot.send_message(
            chat_id,
            f"💻 Бесплатная версия работает на {limit_text}, у тебя уже привязан <b>{old['name']}</b>.\n\n"
            f"Перенести NeiroClean на <b>{a['name']}</b>? На старом компьютере чистка отключится.\n"
            f"Осталось переносов в этом месяце: {left}.",
            reply_markup=kb,
        )

    async def on_act(m: Message):
        code = m.text.split(maxsplit=1)[1][4:].strip()
        await activate(m.chat.id, m.from_user, code)

    async def on_act_check(c: CallbackQuery):
        code = c.data.split(":", 2)[2]
        if not await is_sub(c.from_user.id):
            await c.answer("Пока не вижу подписки. Подпишись и нажми ещё раз 🙂", show_alert=True)
            return
        await c.answer("Подписка есть ✅")
        await activate(c.message.chat.id, c.from_user, code)

    async def on_move(c: CallbackQuery):
        _, _, code, old_prefix = c.data.split(":", 3)
        uid = c.from_user.id
        if moves_left(uid) == 0:
            await c.answer("Лимит переносов исчерпан", show_alert=True)
            return
        old = q1("SELECT * FROM dev WHERE uid=? AND device LIKE ?", uid, old_prefix + "%")
        if old:
            x("DELETE FROM dev WHERE uid=? AND device=?", uid, old["device"])
            x("INSERT INTO moves VALUES(?,?)", uid, int(time.time()))
        await c.answer("Переношу…")
        try:
            await c.message.delete()
        except Exception:
            pass
        await activate(c.message.chat.id, c.from_user, code)

    async def on_devices(m: Message):
        devs = q("SELECT * FROM dev WHERE uid=? ORDER BY last DESC", m.from_user.id)
        if not devs:
            await m.answer("💻 Пока ни один компьютер не привязан. Открой NeiroClean и нажми «Войти через Telegram».")
            return
        tier = tier_of(m.from_user.id)
        lines = [f"• <b>{d['name']}</b> — с {time.strftime('%d.%m.%Y', time.localtime(d['added']))}" for d in devs]
        await m.answer(f"💻 Твои компьютеры ({len(devs)} из {LIMIT[tier]}, версия: {'Pro' if tier == 'pro' else 'бесплатная'}):\n"
                       + "\n".join(lines) + f"\n\nПереносов осталось в этом месяце: {moves_left(m.from_user.id)}")

    # ================= Админ =================
    async def on_stats(m: Message):
        s = q1("SELECT COUNT(*), COUNT(approved) FROM nc")
        d = q1("SELECT COUNT(DISTINCT uid), COUNT(*) FROM dev")
        active = q1("SELECT COUNT(*) FROM dev WHERE last>?", int(time.time()) - 7 * 86400)[0]
        p = q1("SELECT COUNT(*) FROM pro")[0]
        await m.answer(f"🧹 NeiroClean\n"
                       f"Нажали /start — {s[0]}, вошли в канал — {s[1]}\n"
                       f"Активировали программу — {d[0]} чел. ({d[1]} ПК)\n"
                       f"Активны за 7 дней — {active} ПК\n"
                       f"Pro — {p}\n"
                       f"Последняя версия — {cfg().get('latest', '—')}")

    def find_user(arg: str):
        arg = arg.strip()
        if arg.lstrip("-").isdigit():
            return int(arg)
        r = q1("SELECT uid FROM names WHERE lower(name)=lower(?)", arg if arg.startswith("@") else "@" + arg)
        return r["uid"] if r else None

    async def on_user(m: Message):
        parts = m.text.split(maxsplit=1)
        uid = find_user(parts[1]) if len(parts) > 1 else None
        if uid is None:
            await m.answer("Использование: /nc_user <ID или @username>\n(username знаю только у тех, кто активировал программу)")
            return
        sub = await is_sub(uid)
        n = q1("SELECT * FROM names WHERE uid=?", uid)
        st = q1("SELECT * FROM nc WHERE user_id=?", uid)
        devs = q("SELECT * FROM dev WHERE uid=? ORDER BY last DESC", uid)
        fmt = lambda t: time.strftime("%d.%m.%Y %H:%M", time.localtime(t)) if t else "—"
        lines = [f"👤 <b>{n['name'] if n else uid}</b> (ID <code>{uid}</code>)",
                 f"Подписка на {MAIN}: {'✅ есть' if sub else '❌ нет'}",
                 f"Версия: {'⭐ Pro' if tier_of(uid) == 'pro' else 'бесплатная'}",
                 f"Нажал /start: {fmt(st['started'] if st else None)} · вошёл в канал: {fmt(st['approved'] if st else None)}",
                 f"Компьютеры ({len(devs)}):"]
        lines += [f"  • {d['name']} — привязан {fmt(d['added'])}, был в сети {fmt(d['last'])}" for d in devs] or ["  —"]
        lines.append(f"Переносов осталось: {moves_left(uid)}")
        kb = InlineKeyboardMarkup(inline_keyboard=[[B(text="🗑 Отвязать все ПК", callback_data=f"nc:unbind:{uid}")]]) if devs else None
        await m.answer("\n".join(lines), reply_markup=kb)

    async def on_unbind(c: CallbackQuery):
        uid = int(c.data.split(":")[2])
        x("DELETE FROM dev WHERE uid=?", uid)
        await c.answer("Отвязано — программа попросит войти заново", show_alert=True)

    async def on_check_all(m: Message):
        users = [r["uid"] for r in q("SELECT DISTINCT uid FROM dev")]
        if not users:
            await m.answer("Пока никто не активировал программу.")
            return
        msg = await m.answer(f"🔎 Проверяю подписку у {len(users)} пользователей…")
        gone = []
        now = int(time.time())
        for i, uid in enumerate(users):
            ok = await is_sub(uid)
            x("INSERT OR IGNORE INTO names(uid) VALUES(?)", uid)
            x("UPDATE names SET sub=?, checked=? WHERE uid=?", int(ok), now, uid)
            if not ok:
                gone.append(uid)
            if i % 20 == 19:
                await asyncio.sleep(1)       # не упираемся в лимиты Telegram
        names = {r["uid"]: r["name"] for r in q("SELECT uid, name FROM names")}
        text = (f"🧹 Проверено: {len(users)}\n✅ подписаны: {len(users) - len(gone)}\n❌ отписались: {len(gone)}")
        if gone:
            text += "\n\nОтписались (чистка у них отключится при следующей проверке):\n" + \
                    "\n".join(f"• {names.get(u) or u} (<code>{u}</code>)" for u in gone[:30])
            if len(gone) > 30:
                text += f"\n…и ещё {len(gone) - 30}"
        await msg.edit_text(text)

    async def on_help(m: Message):
        await m.answer("🧹 <b>Команды NeiroClean</b>\n"
                       "/nc_stats — общая статистика\n"
                       "/nc_check — проверить подписку у всех, кто активировал программу\n"
                       "/nc_user ID или @ник — всё о пользователе (подписка, ПК, даты)\n"
                       "/nc_pro ID — выдать Pro, /nc_pro -ID — снять\n"
                       "/nc_version 0.2.12 — сообщить о новой версии\n"
                       "/devices — мои компьютеры (видят все)\n"
                       "/nc_here — написать в закрытом канале, чтобы подключить его")

    async def on_version(m: Message):
        parts = m.text.split()
        if len(parts) < 2:
            await m.answer("Использование: /nc_version 0.2.1")
            return
        c = cfg()
        c["latest"] = parts[1]
        save_cfg(c)
        await m.answer(f"✅ Программа будет предлагать обновиться до {parts[1]}")

    async def on_pro(m: Message):
        parts = m.text.split()
        if len(parts) < 2 or not parts[1].lstrip("-").isdigit():
            await m.answer("Использование: /nc_pro <ID> (снять: /nc_pro -<ID>)")
            return
        uid = int(parts[1])
        if uid < 0:
            x("DELETE FROM pro WHERE uid=?", -uid)
            await m.answer(f"Pro снят с {-uid}")
        else:
            x("INSERT OR REPLACE INTO pro VALUES(?,?)", uid, int(time.time()))
            await m.answer(f"⭐ Pro выдан {uid}")

    # ================= Веб-сервис для программы =================
    async def w_start(req: web.Request):
        try:
            data = await req.json()
            device = str(data["device"])[:64]
            name = html.escape(str(data.get("name", "ПК"))[:40]) or "ПК"
            ver = str(data.get("ver", ""))[:20]
        except Exception:
            return web.json_response({"status": "error"}, status=400)
        now = int(time.time())
        x("DELETE FROM act WHERE created<?", now - CODE_TTL)
        code = secrets.token_urlsafe(9).replace("-", "x").replace("_", "y")
        x("INSERT INTO act(code, device, name, ver, created) VALUES(?,?,?,?,?)", code, device, name, ver, now)
        return web.json_response({"status": "ok", "code": code,
                                  "url": f"https://t.me/{me.get('u', '')}?start=act_{code}"})

    async def w_poll(req: web.Request):
        a = q1("SELECT * FROM act WHERE code=?", req.query.get("code", ""))
        if not a or time.time() - a["created"] > CODE_TTL:
            return web.json_response({"status": "expired"})
        if a["token"]:
            x("DELETE FROM act WHERE code=?", a["code"])
            return web.json_response({"status": "ok", "token": a["token"], "latest": cfg().get("latest", "")})
        return web.json_response({"status": "wait"})

    async def w_refresh(req: web.Request):
        try:
            data = await req.json()
            t = read_token(str(data["token"]))
        except Exception:
            t = None
        if not t:
            return web.json_response({"status": "denied", "reason": "token"})
        uid, device = t["u"], t["d"]
        if not q1("SELECT 1 FROM dev WHERE uid=? AND device=?", uid, device):
            return web.json_response({"status": "denied", "reason": "device"})
        if not await is_sub(uid):
            return web.json_response({"status": "denied", "reason": "nosub", "channel": main_url()})
        x("UPDATE dev SET last=? WHERE uid=? AND device=?", int(time.time()), uid, device)
        return web.json_response({"status": "ok", "token": make_token(uid, device, tier_of(uid), t.get("n", "")),
                                  "latest": cfg().get("latest", "")})

    async def w_pub(req: web.Request):
        return web.Response(text=PUB_PEM)

    async def on_startup(*_a, **_k):
        me["u"] = (await bot.get_me()).username
        app = web.Application(client_max_size=4096)
        app.router.add_post("/nc/start", w_start)
        app.router.add_get("/nc/poll", w_poll)
        app.router.add_post("/nc/refresh", w_refresh)
        app.router.add_get("/nc/pubkey", w_pub)
        runner = web.AppRunner(app, access_log=None)
        await runner.setup()
        await web.TCPSite(runner, "0.0.0.0", PORT).start()
        # Меню команд: всем — /devices, админам — плюс команды NeiroClean (старые команды бота сохраняем)
        try:
            ours_user = [BotCommand(command="devices", description="Мои компьютеры с NeiroClean")]
            ours_admin = [BotCommand(command="nc_help", description="NeiroClean: все команды"),
                          BotCommand(command="nc_stats", description="NeiroClean: статистика"),
                          BotCommand(command="nc_check", description="NeiroClean: проверить подписки"),
                          BotCommand(command="nc_user", description="NeiroClean: пользователь по ID/@нику")]
            # Меню может быть задано отдельно для русского языка — обновляем и общее, и русское
            for lang in (None, "ru"):
                base = await bot.get_my_commands(language_code=lang)
                if lang and not base:
                    continue
                names = {c.command for c in base}
                merged = list(base) + [c for c in ours_user if c.command not in names]
                await bot.set_my_commands(merged, language_code=lang)
                for a in admins:
                    await bot.set_my_commands(merged + [c for c in ours_admin if c.command not in names],
                                              scope=BotCommandScopeChat(chat_id=a), language_code=lang)
        except Exception:
            log.exception("set_my_commands")
        log.warning("neiroclean_gate: веб-сервис на порту %s", PORT)

    # ================= Регистрация =================
    def first(observer, handler, *filters):
        # Наш обработчик — первым, чтобы основной /start его не перехватил
        observer.register(handler, *filters)
        observer.handlers.insert(0, observer.handlers.pop())

    is_admin = F.from_user.id.in_(admins)
    first(dp.message, on_start, CommandStart(deep_link=True), F.text.regexp(r"^/start\s+(neiroclean|nc)$"))
    first(dp.message, on_act, CommandStart(deep_link=True), F.text.regexp(r"^/start\s+act_[A-Za-z0-9]+$"))
    first(dp.message, on_devices, Command("devices"))
    first(dp.message, on_stats, Command("nc_stats"), is_admin)
    first(dp.message, on_version, Command("nc_version"), is_admin)
    first(dp.message, on_pro, Command("nc_pro"), is_admin)
    first(dp.message, on_user, Command("nc_user"), is_admin)
    first(dp.message, on_check_all, Command("nc_check"), is_admin)
    first(dp.message, on_help, Command("nc_help"), is_admin)
    first(dp.callback_query, on_unbind, F.data.startswith("nc:unbind:"), is_admin)
    first(dp.callback_query, on_check, F.data == "nc:check")
    first(dp.callback_query, on_act_check, F.data.startswith("nc:a:"))
    first(dp.callback_query, on_move, F.data.startswith("nc:mv:"))
    dp.chat_join_request.register(on_join)
    dp.channel_post.register(on_here, F.text == "/nc_here")
    dp.startup.register(on_startup)
    log.debug("neiroclean_gate: подключён, основной канал %s", MAIN)
