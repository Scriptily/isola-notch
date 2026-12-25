"""Writes assets/glyphs.txt: what the emoji panel lists, and the words that find each.

    python tools/emoji/make.py <folder with emoji-test.txt, annotations.json and annotationsDerived.json>

The emoji, their order and names are Unicode's (https://www.unicode.org/Public/emoji/latest/emoji-test.txt) and the
search words are CLDR's (https://github.com/unicode-org/cldr-json: annotations/en and annotationsDerived/en), both
under the Unicode License v3. The kaomoji, the choice of symbols and the extra words are Isola's own.

One line each: the characters, the same with * where a skin tone goes (when it takes one), its name, its other words.
A word with ! is what people call it: typed, it comes before the others that have it. Lines that start with @ begin a
section: its list, id, name and icon.
"""
import json, os, re, sys, unicodedata

src = sys.argv[1]
root = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..')
words = {}
for f, key in (('annotations.json', 'annotations'), ('annotationsDerived.json', 'annotationsDerived')):
    for k, v in json.load(open(os.path.join(src, f), encoding='utf-8'))[key]['annotations'].items():
        words[k.replace('\ufe0f', '')] = v.get('default', [])

# what people call them in chats, where that isn't in Unicode's words
ALSO = {
    '😂': 'lol lmao haha laugh', '🤣': 'rofl', '💀': 'dead lmao', '😭': 'sob crying', '🔥': 'lit hot', '👍': '+1 thumbsup yes like', '👎': '-1 thumbsdown no dislike', '🙏': 'pray please thanks ty',
    '❤️': 'love <3 heart', '💯': '100 hundred', '🎉': 'tada party congrats', '✅': 'done yes check', '❌': 'no wrong x', '👀': 'look eyes', '🤷': 'shrug idk', '🤦': 'facepalm',
    '😍': 'inlove', '🥺': 'pleading please', '😎': 'cool', '🤔': 'hmm think', '👏': 'clap', '🙄': 'eyeroll', '😅': 'sweat phew', '🫡': 'salute sir',
    '🫠': 'melting', '✨': 'sparkles', '🚀': 'launch ship it', '🤝': 'deal handshake', '👌': 'ok perfect okay', '✌️': 'peace', '🤞': 'fingers crossed luck', '💪': 'strong flex',
    '🥳': 'party', '😴': 'sleep zzz', '🤯': 'mind blown', '⚠️': 'warning caution', '😢': 'cry sad', '🙂': 'smile', '👋': 'wave hi hello bye', '💩': 'poop',
    '🎂': 'birthday cake', '💰': 'money', '🚗': 'car', '🤢': 'sick', '🌙': 'moon', '🌧️': 'rain', '❄️': 'snow', '🌸': 'flower',
    '🎵': 'music', '🎮': 'game', '💻': 'computer', '📖': 'book read', '⏰': 'time clock alarm', '👉': 'point right', '👇': 'down', '👆': 'up',
    '👈': 'left', '❓': 'question', '😘': 'kiss', '💡': 'idea', '📺': 'tv', '📧': 'mail email', '🎁': 'gift present', '💃': 'dance',
    '🥶': 'cold', '🥵': 'hot', '✈️': 'plane flight', '🏠': 'home', '🔒': 'lock', '🔍': 'search', '🗑️': 'trash', '📅': 'calendar date',
    '📌': 'pin', '🔗': 'link', '🐛': 'bug', '🤗': 'hug', '🌞': 'sunny', '☀️': 'sun', '😡': 'mad', '💤': 'zzz',
    '🏃': 'run', '🍔': 'food', '🍺': 'beer', '🥤': 'drink', '⭐': 'star', '🎄': 'christmas xmas', '😱': 'scream scared', '🤮': 'puke',
    '👑': 'king crown', '💣': 'bomb', '🔔': 'bell', '📷': 'camera photo', '🐱': 'cat', '🐶': 'dog', '☕': 'coffee', '🍰': 'dessert',
    '❗': 'important', '😮': 'wow', '🎶': 'song', '💼': 'work', '🏆': 'win trophy', '🥇': 'first gold',
}
GROUPS = [('Smileys & Emotion', 'smileys', 'Smileys', '😀'), ('People & Body', 'people', 'People', '👋'), ('Animals & Nature', 'nature', 'Animals and nature', '🐻'),
          ('Food & Drink', 'food', 'Food and drink', '🍔'), ('Travel & Places', 'travel', 'Travel and places', '🚗'), ('Activities', 'activities', 'Activities', '⚽'),
          ('Objects', 'objects', 'Objects', '💡'), ('Symbols', 'symbols', 'Symbols', '❤️')]

groups, tones, group, sub = {}, {}, None, None
rows = []
for line in open(os.path.join(src, 'emoji-test.txt'), encoding='utf-8'):
    if line.startswith('# group: '): group = line[9:].strip(); continue
    if line.startswith('# subgroup: '): sub = line[12:].strip(); continue
    m = re.match(r'([0-9A-F ]+?)\s*; fully-qualified\s+# \S+ E[\d.]+ (.+)', line)
    if not m or group == 'Component': continue
    s = ''.join(chr(int(c, 16)) for c in m[1].split())
    t = {c for c in s if '\U0001F3FB' <= c <= '\U0001F3FF'}
    if not t: rows.append((group, sub, s, m[2]))
    elif t == {'\U0001F3FB'}: tones[s.replace('\U0001F3FB', '').replace('\ufe0f', '')] = s.replace('\U0001F3FB', '*')
for g, sub, s, name in rows:
    if g == 'Flags':
        if sub != 'flag': continue   # Windows draws a country's flag as its two letters
        g = 'Symbols'
    groups.setdefault(g, []).append((s, name))

out = ['# Made by tools/emoji/make.py. Emoji names and words: Copyright (c) 1991-2026 Unicode, Inc., Unicode License v3 (https://www.unicode.org/license.txt)']
def add(ch, tone, name, more):
    have = set(re.findall(r'\w+', name.lower())); w = []
    for x in more:
        for y in x.lower().split():
            if (y[0] == '!' or y not in have) and y.lstrip('!') not in w and '!' + y.lstrip('!') not in w: w.append(y)
    out.append('\t'.join((ch, tone, name, ' '.join(w))))

for g, id, name, icon in GROUPS:
    out.append(f'@emoji\t{id}\t{name}\t{icon}')
    for s, n in groups[g]:
        bare = s.replace('\ufe0f', '')
        add(s, tones.get(bare, ''), n, ['!' + w for w in ALSO.get(s, '').split()] + words.get(bare, []))

KAO = [('happy', 'Happy', '^‿^', '''(＾▽＾)|happy smile;(◕‿◕)|happy smile cute;(≧◡≦)|happy delighted;٩(◕‿◕)۶|happy yay cheer;ヽ(・∀・)ﾉ|happy yay;(*^▽^*)|happy blush;(´▽`)|happy relieved;＼(^o^)／|yay hooray cheer;(⌒‿⌒)|smile;(o^▽^o)|happy joy;(ﾉ◕ヮ◕)ﾉ*:･ﾟ✧|sparkles magic yay;(¬‿¬)|smirk sly;( ͡° ͜ʖ ͡°)|lenny smirk;(•̀ᴗ•́)و|determined go fight win;(⌐■_■)|cool sunglasses;ᕕ( ᐛ )ᕗ|run happy walk;(˶ᵔ ᵕ ᵔ˶)|happy soft cute;٩(ˊᗜˋ*)و|cheer yay'''),
       ('love', 'Love', '♡', '''(♡°▽°♡)|love heart;(づ｡◕‿‿◕｡)づ|hug love;(っ◔◡◔)っ ♥|hug love heart;(´ ε ` )♡|kiss;( ˘ ³˘)♥|kiss;(◍•ᴗ•◍)❤|love heart cute;(⊃｡•́‿•̀｡)⊃|hug;♡( ◡‿◡ )|love heart;(ɔ◔‿◔)ɔ ♥|hug love;(*¯ ³¯*)♡|kiss;(⁄ ⁄•⁄ω⁄•⁄ ⁄)|blush shy embarrassed;(„• ֊ •„)|shy cute;<3|heart love;</3|broken heart'''),
       ('sad', 'Sad', '╥﹏╥', '''(╥﹏╥)|cry sad tears;(T_T)|cry sad;(;﹏;)|cry sad;(ಥ﹏ಥ)|cry sad tears;(｡•́︿•̀｡)|sad pout;(っ˘̩╭╮˘̩)っ|sad hug;ಥ_ಥ|cry sad;(个_个)|cry;(´；ω；`)|cry sad;(︶︹︶)|sad sigh;(－‸ლ)|facepalm;(；一_一)|awkward sweat;(ᵕ—ᴗ—)|sigh tired;(∪｡∪)｡｡｡zzz|sleep tired;(-_-) zzz|sleep tired'''),
       ('angry', 'Angry', '╬ಠ益ಠ', '''(╯°□°)╯︵ ┻━┻|table flip rage;┻━┻ ︵ヽ(`Д´)ﾉ︵ ┻━┻|table flip rage;(ノಠ益ಠ)ノ彡┻━┻|table flip rage;(╬ಠ益ಠ)|angry rage;(ಠ_ಠ)|disapprove stare look;ಠ_ಠ|disapprove stare look;(¬_¬)|annoyed side eye;(｀ε´)|angry pout;(ง'̀-'́)ง|fight;(•ˋ _ ˊ•)|angry;凸(-_-)凸|rude finger;щ(゜ロ゜щ)|why frustrated;(－_－) |annoyed unamused;(눈_눈)|annoyed stare'''),
       ('acts', 'Acts', '¯\\_(ツ)_/¯', '''¯\\_(ツ)_/¯|shrug idk whatever;┬─┬ノ( º _ ºノ)|put table back calm unflip;ヾ(＾∇＾)|wave hello hi bye;(^_^)/|wave hello hi;(ʘ‿ʘ)╯|wave hello hi;m(_ _)m|bow sorry thanks;(シ_ _)シ|bow sorry;(⊙_⊙)|shock surprised;(°ロ°)|shock surprised;Σ(°△°|||)|shock surprised;w(°ｏ°)w|wow surprised;(・_・ヾ|confused hmm;(・・ ) ?|confused question;(￣ヘ￣)|hmm thinking;♪~(´ε｀ )|whistle music;ヾ(⌐■_■)ノ♪|dance music cool;♪┏(・o･)┛♪|dance music;(ﾟ´Д｀ﾟ)ﾟ|cry shock;(⌒_⌒;)|awkward sweat nervous;(￣▽￣)ノ|hey ok;( •_•)>⌐■-■|sunglasses cool deal with it;(ノ´ヮ`)ノ*: ･ﾟ|magic sparkles;φ(．．)|write note;_(:3 」∠)_|lie down lazy tired;(o_O)|confused what'''),
       ('animals', 'Animals', 'ʕ•ᴥ•ʔ', '''ʕ•ᴥ•ʔ|bear;ʕっ•ᴥ•ʔっ|bear hug;(=^･ω･^=)|cat;(=①ω①=)|cat;ฅ^•ﻌ•^ฅ|cat paws;(^・ω・^ )|cat;∪･ω･∪|dog;▼・ᴥ・▼|dog;(U・x・U)|dog;(\\_/)|bunny rabbit;( •ㅅ•)|bunny rabbit;(・Θ・)|bird;<コ:彡|squid;>°))))彡|fish;(°)#))<<|fish;/╲/\\╭( ͡° ͡° ͜ʖ ͡° ͡°)╮/\\╱\\|spider;~(˘▾˘~)|swim dance;^._.^|bat cat'''),
       ('classic', 'Classic', ':-)', ''':-)|smile happy;:)|smile happy;:-(|sad;:(|sad;;-)|wink;;)|wink;:-D|grin laugh happy;:D|grin laugh happy;XD|laugh lol;:-P|tongue;:P|tongue;:-O|surprised wow;:-/|unsure hmm;:-||neutral flat;:'(|cry sad;:'-)|happy tears;B-)|cool sunglasses;>:(|angry;:3|cat cute;:*|kiss;O:-)|angel;>_<|frustrated ouch;^_^|happy smile;-_-|annoyed unamused;o/|wave hi;\\o/|yay hooray cheer;*shrug*|shrug;@}->--|rose flower''')]
for id, name, icon, items in KAO:
    out.append(f'@kaomoji\t{id}\t{name}\t{icon}')
    for it in re.split(r'(?<=[a-z]);(?=.)', items):
        ch, _, w = it.rpartition('|'); w = w.strip().split()
        out.append('\t'.join((ch.strip() or ch, '', w[0], ' '.join(w[1:]))))

SYM = [('punct', 'Punctuation', '§', '— – … “ ” ‘ ’ „ ‚ « » ‹ › • · ‣ § ¶ † ‡ ¡ ¿ © ® ™ ° № ‰ ′ ″ ‽ ¦ ⁂ ‐ ­ '.replace('\u00ad', '')),
       ('money', 'Currency', '€', '€ £ ¥ ¢ ₩ ₹ ₽ ₺ ₪ ₫ ₱ ₦ ₴ ₿ ₡ ₲ ₵ ₸ ₭ ƒ ¤'),
       ('math', 'Math', '±', '± × ÷ − ≠ ≈ ≤ ≥ ≡ ∞ √ ∛ ∑ ∏ ∫ ∂ ∆ ∇ ∈ ∉ ⊂ ⊃ ⊆ ⊇ ∪ ∩ ∅ ∀ ∃ ∧ ∨ ¬ ⊕ ⊗ ∝ ∠ ⊥ ∥ ∴ ∵ ½ ⅓ ⅔ ¼ ¾ ⅛ ⅜ ⅝ ⅞ ℃ ℉ ℝ ℕ ℤ'),
       ('arrows', 'Arrows', '→', '→ ← ↑ ↓ ↔ ↕ ↗ ↘ ↖ ↙ ⇒ ⇐ ⇑ ⇓ ⇔ ↩ ↪ ↺ ↻ ⟳ ➜ ➔ ➤ ↦ ↵ ⇥ ⇤ ⇧ ⇪ ▲ ▼ ◀ ▶'),
       ('shapes', 'Shapes', '★', '★ ☆ ● ○ ◉ ◌ ■ □ ▪ ▫ ◆ ◇ ◈ △ ▽ ◁ ▷ ♠ ♣ ♥ ♦ ♡ ♪ ♫ ♩ ♬ ♭ ♮ ♯ ✓ ✔ ✗ ✘ ☐ ☑ ☒ ✦ ✧ ✶ ❖ ☼ ☾ ⌘ ⌥ ⌃ ⏎ ⌫ ⎋ █ ▓ ▒ ░ ─ │ ┌ ┐ └ ┘ ├ ┤ ┬ ┴ ┼'),
       ('super', 'Small numbers', 'x²', '⁰ ¹ ² ³ ⁴ ⁵ ⁶ ⁷ ⁸ ⁹ ⁺ ⁻ ⁼ ⁿ ₀ ₁ ₂ ₃ ₄ ₅ ₆ ₇ ₈ ₉ ₊ ₋ ① ② ③ ④ ⑤ ⑥ ⑦ ⑧ ⑨ ⑩ Ⅰ Ⅱ Ⅲ Ⅳ Ⅴ Ⅵ Ⅶ Ⅷ Ⅸ Ⅹ'),
       ('greek', 'Greek', 'Ω', 'α β γ δ ε ζ η θ ι κ λ μ ν ξ ο π ρ σ ς τ υ φ χ ψ ω Α Β Γ Δ Ε Ζ Η Θ Ι Κ Λ Μ Ν Ξ Ο Π Ρ Σ Τ Υ Φ Χ Ψ Ω'),
       ('letters', 'Letters', 'é', 'á à â ä ã å æ ā ç č ć ð đ é è ê ë ē ę ğ í ì î ï ī ı ł ñ ń ó ò ô ö õ ø œ ō ř š ś ș ß þ ț ú ù û ü ū ů ý ÿ ž ź ż Á À Â Ä Ã Å Æ Ç Č É È Ê Ë Í Î Ï İ Ł Ñ Ó Ò Ô Ö Õ Ø Œ Š Ş Ú Ù Û Ü Ý Ž')]
MORE = {'—': 'long', '…': 'dots three', '→': '!right !arrow', '←': '!left', '↑': '!up', '↓': '!down', '✓': '!tick !check done yes', '✔': 'tick done yes', '✗': 'cross no wrong', '✘': 'cross no wrong', '×': 'times multiply x', '÷': 'divide',
        '±': 'plusminus', '≠': 'not equals', '≤': 'less equals', '≥': 'greater equals', '≈': 'approximately about', '°': 'degrees', '™': 'tm', '©': 'c', '®': 'r', '€': 'eur', '£': 'gbp', '¥': 'yen jpy yuan cny', '¢': 'cents',
        '₿': 'btc', '₹': 'inr', '₩': 'krw', '₽': 'rub', '√': 'sqrt', '∞': 'forever', '★': 'favorite', '⌘': 'mac cmd command', '⌥': 'mac', '½': 'half', '•': 'dot', '·': 'dot', '‽': '?!', '¡': 'spanish', '¿': 'spanish'}
NAMES = {'—': 'em dash', '–': 'en dash', '…': 'ellipsis', '“': 'left double quote', '”': 'right double quote', '‘': 'left single quote', '’': 'apostrophe, right single quote', '⌘': 'command key', '⌥': 'option key', '¶': 'paragraph sign', '−': 'minus sign', '⎋': 'escape key', '⏎': 'return key', '⌫': 'delete key'}
for id, name, icon, items in SYM:
    out.append(f'@symbol\t{id}\t{name}\t{icon}')
    for ch in items.split():
        n = NAMES.get(ch) or unicodedata.name(ch).lower()
        for a, b in (('greek small letter ', ''), ('greek capital letter ', 'capital '), ('latin small letter ', ''), ('latin capital letter ', 'capital '), ('vulgar fraction ', ''), ('box drawings light ', 'line '), ('black ', ''), ('ballot ', ''), ('white ', 'outlined ')): n = n.replace(a, b)
        plain = unicodedata.normalize('NFKD', ch)[0]
        extra = [MORE.get(ch, '')] + ([plain] if plain != ch and plain.isalnum() else []) + (['minus'] if n == 'minus sign' else [])
        add(ch, '', n, extra)
open(os.path.join(root, 'assets', 'glyphs.txt'), 'w', encoding='utf-8', newline='\n').write('\n'.join(out) + '\n')
print(len(out), 'lines', {k: len(v) for k, v in groups.items()}, len(tones), 'with skin tones')
