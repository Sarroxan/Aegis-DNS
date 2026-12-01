"""Builds the Aegis DNS setup guide.

    python3 make.py          writes guide.html
    python3 make.py --pdf    also prints it to "../docs/Aegis DNS Setup Guide.pdf" with Chrome

Screenshots live in img/: s1-s4 are the Control Panel steps (Windows 10),
app-*.png are the Aegis DNS screens, captured at 2x scale.
"""
import base64, pathlib, shutil, subprocess, sys

ROOT = pathlib.Path(__file__).resolve().parent
PDF = ROOT.parent / 'docs' / 'Aegis DNS Setup Guide.pdf'
RELEASES = 'github.com/Sarroxan/Aegis-DNS/releases'

def img(name):
    return 'data:image/png;base64,' + base64.b64encode((ROOT / 'img' / f'{name}.png').read_bytes()).decode()

# Aegis "Shield" palette (MainForm/Controls.cs → Theme). Violet #A78BFA is too pale for text
# on white paper, so the inside pages use a deeper violet for text and step numbers.
T = dict(
    dark='#0D0A1A', tile='#171228', violet='#A78BFA', violetInk='#1A0F3D', text='#EEEAF8', muted='#9A91B5',
    bg='#ffffff', ink='#17132A', mute='#5E5875', line='#E6E2F0', accent='#6D4BD8', tint='#F2EEFF', panel='#F7F5FC',
)

ICON = ('<svg class="icon" viewBox="0 0 100 100" xmlns="http://www.w3.org/2000/svg">'
        '<rect width="100" height="100" rx="22" fill="#0D0A1A"/><circle cx="50" cy="50" r="34" fill="#A78BFA"/>'
        '<circle cx="50" cy="50" r="26" fill="none" stroke="#1A0F3D" stroke-width="3"/>'
        '<path d="M38 64 L50 35 L62 64" fill="none" stroke="#1A0F3D" stroke-width="7" stroke-linecap="round" stroke-linejoin="round"/></svg>')

CSS = f"""
@page {{ size: A4; margin: 0; }}
* {{ box-sizing: border-box; margin: 0; padding: 0; }}
html {{ -webkit-print-color-adjust: exact; print-color-adjust: exact; }}
body {{ font-family: 'Inter', sans-serif; color: {T['ink']}; font-size: 10.5pt; line-height: 1.5; }}
.page {{ width: 210mm; height: 297mm; position: relative; overflow: hidden; background: {T['bg']};
        padding: 20mm 18mm 18mm; page-break-after: always; display: flex; flex-direction: column; }}
.page:last-child {{ page-break-after: auto; }}
.mono {{ font-family: 'DejaVu Sans Mono', monospace; }}
.runner {{ display: flex; justify-content: space-between; align-items: center; font-size: 8pt; color: {T['mute']};
          text-transform: uppercase; letter-spacing: .12em; border-bottom: 1px solid {T['line']};
          padding-bottom: 3mm; margin-bottom: 9mm; }}
.runner .brand {{ display: flex; align-items: center; gap: 2.2mm; }}
.runner .icon {{ width: 5mm; height: 5mm; }}
.foot {{ position: absolute; bottom: 9mm; left: 18mm; right: 18mm; display: flex; justify-content: space-between;
        font-size: 8pt; color: {T['mute']}; }}
h2 {{ font-family: 'Inter Display', 'Inter'; font-weight: 700; font-size: 22pt; letter-spacing: -.02em; line-height: 1.15; margin-bottom: 3mm; }}
h3 {{ font-family: 'Inter Display', 'Inter'; font-weight: 650; font-size: 13pt; letter-spacing: -.01em; margin-bottom: 2mm; }}
.lede {{ color: {T['mute']}; font-size: 11pt; max-width: 155mm; margin-bottom: 7mm; }}
p + p {{ margin-top: 2mm; }}
b, strong {{ font-weight: 650; }}
.ui {{ font-weight: 600; background: {T['panel']}; border: 1px solid {T['line']}; border-radius: 1.2mm; padding: 0 1.4mm; }}
.addr {{ font-family: 'DejaVu Sans Mono', monospace; font-weight: 700; color: {T['accent']}; white-space: nowrap; }}
.link {{ font-weight: 700; color: {T['accent']}; }}
ol.list, ul.list {{ padding-left: 5mm; }}
.list li {{ margin: 1.2mm 0; padding-left: 1mm; }}
.list li::marker {{ color: {T['accent']}; font-weight: 700; }}

table.ad {{ width: 100%; border-collapse: collapse; margin: 2mm 0 8mm; }}
table.ad th {{ text-align: left; font-size: 8pt; text-transform: uppercase; letter-spacing: .1em; color: {T['mute']};
              font-weight: 600; padding: 2mm 3mm; border-bottom: 1.5px solid {T['ink']}; }}
table.ad td {{ padding: 3.2mm 3mm; border-bottom: 1px solid {T['line']}; font-size: 11pt; }}
table.ad td.addr {{ font-size: 12.5pt; }}

.note {{ background: {T['tint']}; border-left: 3px solid {T['accent']}; padding: 3.5mm 4.5mm; border-radius: 0 2mm 2mm 0; font-size: 9.5pt; margin-top: 3mm; }}
.note b:first-child {{ color: {T['accent']}; }}
.warn {{ background: #fff4e0; border-left: 3px solid #e09b00; padding: 3.5mm 4.5mm; border-radius: 0 2mm 2mm 0; font-size: 9.5pt; margin-top: 3mm; }}
.warn b:first-child {{ color: #a36a00; }}

.step {{ display: grid; grid-template-columns: 14mm minmax(0,1fr) 82mm; gap: 6mm; padding: 6mm 0; border-top: 1px solid {T['line']}; }}
.step:first-of-type {{ border-top: 0; padding-top: 0; }}
.step.noimg {{ grid-template-columns: 14mm minmax(0,1fr); }}
.num {{ width: 12mm; height: 12mm; border-radius: 50%; background: {T['accent']}; color: #fff; font-family: 'Inter Display', 'Inter';
       font-weight: 800; font-size: 15pt; line-height: 1; display: flex; align-items: center; justify-content: center; }}
.shot {{ width: 82mm; border-radius: 2mm; border: 1px solid {T['line']}; box-shadow: 0 2mm 6mm rgba(23,19,42,.12); display: block; }}
.cap {{ font-size: 8pt; color: {T['mute']}; margin-top: 2mm; }}
.kicker {{ font-size: 8pt; text-transform: uppercase; letter-spacing: .14em; color: {T['accent']}; font-weight: 700; margin-bottom: 1.5mm; }}
.cols {{ display: grid; grid-template-columns: 1fr 1fr; gap: 8mm; }}
.card {{ background: {T['panel']}; border-radius: 3mm; padding: 6mm; border: 1px solid {T['line']}; }}
.card h3 {{ font-size: 11.5pt; }}
.card p, .card li {{ font-size: 9.5pt; }}
.steps11 li {{ margin: 3mm 0; }}
.tagline {{ display: inline-block; font-size: 7.5pt; font-weight: 700; letter-spacing: .1em; text-transform: uppercase;
           color: {T['violetInk']}; background: {T['violet']}; border-radius: 10mm; padding: .6mm 2.4mm; margin-left: 2mm; vertical-align: 1px; }}

/* app pages */
.apps {{ display: grid; grid-template-columns: 58mm 58mm; justify-content: center; gap: 12mm; margin: 2mm 0 0; }}
.app {{ width: 100%; border-radius: 3mm; display: block; box-shadow: 0 2.5mm 8mm rgba(13,10,26,.25); }}
.applist {{ display: grid; grid-template-columns: 1fr 1fr; gap: 3mm 8mm; }}
.applist div {{ font-size: 9.5pt; }}
.applist b {{ display: block; font-size: 10pt; }}
.setgrid {{ display: grid; grid-template-columns: 70mm minmax(0,1fr); gap: 9mm; align-items: start; }}
.opt {{ padding: 3.2mm 0; border-top: 1px solid {T['line']}; }}
.opt:first-child {{ border-top: 0; padding-top: 0; }}
.opt h3 {{ font-size: 11.5pt; margin-bottom: .8mm; }}
.opt p {{ font-size: 9.5pt; }}

/* cover */
.cover {{ background: {T['dark']}; color: {T['text']}; padding: 0; }}
.cover .in {{ padding: 24mm 20mm 22mm; height: 100%; display: flex; flex-direction: column; position: relative; z-index: 2; }}
.cover .glow {{ position: absolute; width: 200mm; height: 200mm; right: -75mm; top: -55mm; border-radius: 50%;
               background: radial-gradient(circle, rgba(167,139,250,.45) 0%, rgba(167,139,250,0) 65%); z-index: 1; }}
.cover .grid {{ position: absolute; inset: 0; z-index: 1; opacity: .06;
               background-image: linear-gradient(#fff 1px, transparent 1px), linear-gradient(90deg, #fff 1px, transparent 1px);
               background-size: 10mm 10mm; }}
.cover .brand {{ display: flex; align-items: center; gap: 4mm; }}
.cover .brand .icon {{ width: 15mm; height: 15mm; }}
.cover .brand .name {{ font-family: 'Inter Display', 'Inter'; font-weight: 700; font-size: 17pt; letter-spacing: -.01em; }}
.cover .tag {{ display: inline-block; font-size: 8.5pt; letter-spacing: .16em; text-transform: uppercase; font-weight: 700;
              color: {T['violet']}; border: 1px solid {T['violet']}; border-radius: 10mm; padding: 1.5mm 4mm; width: fit-content; margin-top: 38mm; }}
.cover h1 {{ font-family: 'Inter Display', 'Inter'; font-weight: 700; font-size: 44pt; line-height: 1.04; letter-spacing: -.03em; margin-top: 7mm; }}
.cover h1 span {{ color: {T['violet']}; }}
.cover .sub {{ font-size: 13pt; margin-top: 6mm; max-width: 140mm; color: {T['muted']}; }}
.cover .qr {{ margin-top: auto; border-radius: 3mm; padding: 6mm 7mm; background: {T['tile']}; border: 1px solid rgba(167,139,250,.22); }}
.cover .qr .row {{ display: flex; justify-content: space-between; padding: 2.2mm 0; font-size: 10pt; }}
.cover .qr .row + .row {{ border-top: 1px solid rgba(154,145,181,.22); }}
.cover .qr .k {{ color: {T['muted']}; }}
.cover .qr .v {{ font-family: 'DejaVu Sans Mono', monospace; font-weight: 700; color: {T['text']}; }}
"""

def runner(section, n):
    return (f'<div class="runner"><span class="brand">{ICON}<span>Aegis DNS · Windows setup</span></span><span>{section}</span></div>',
            f'<div class="foot"><span>Switch your PC to Quad9 DNS</span><span>{n}</span></div>')

def pages():
    t = T
    out = []

    out.append(f"""<section class="page cover"><div class="grid"></div><div class="glow"></div><div class="in">
<div class="brand">{ICON}<span class="name">Aegis DNS</span></div>
<div class="tag">Windows setup guide</div>
<h1>Switch your PC to<br><span>Quad9 DNS</span></h1>
<p class="sub">One click with the Aegis DNS app, or step by step by hand. For Windows 10 and Windows 11.</p>
<div class="qr">
  <div class="row"><span class="k">IPv4 preferred</span><span class="v">9.9.9.9</span></div>
  <div class="row"><span class="k">IPv4 alternate</span><span class="v">149.112.112.112</span></div>
  <div class="row"><span class="k">IPv6 preferred</span><span class="v">2620:fe::fe</span></div>
  <div class="row"><span class="k">IPv6 alternate</span><span class="v">2620:fe::9</span></div>
</div></div></section>""")

    r, f = runner('Before you start', 2)
    out.append(f"""<section class="page inner">{r}
<h2>Before you start</h2>
<p class="lede">DNS turns website names into addresses your computer can reach. By default Windows uses your internet provider's DNS. This guide points it at Quad9 instead, a free service that also blocks known harmful websites.</p>
<h3>The addresses you'll need</h3>
<table class="ad"><thead><tr><th>Connection</th><th>Preferred DNS server</th><th>Alternate DNS server</th></tr></thead>
<tbody><tr><td>IPv4 <span style="color:{t['mute']}">(everyone)</span></td><td class="addr">9.9.9.9</td><td class="addr">149.112.112.112</td></tr>
<tr><td>IPv6 <span style="color:{t['mute']}">(only if you use it)</span></td><td class="addr">2620:fe::fe</td><td class="addr">2620:fe::9</td></tr></tbody></table>
<p style="font-size:9.5pt;color:{t['mute']};margin:-5mm 0 7mm">You only need these if you set Quad9 by hand. The Aegis DNS app enters them for you.</p>
<div class="cols">
 <div class="card"><h3>You will need</h3><ul class="list">
  <li>A Windows 10 or 11 PC</li>
  <li>An administrator account (Windows will ask for permission)</li>
  <li>About five minutes by hand, or one click with the app</li></ul></div>
 <div class="card"><h3>Pick your method</h3><ul class="list">
  <li><b>Aegis DNS app</b>, easiest, Windows 10 and 11: pages 3–5</li>
  <li><b>Control Panel</b>, Windows 10 and 11: pages 6–8</li>
  <li><b>Settings app</b>, Windows 11 only: page 9</li></ul></div>
</div>
<div class="note"><b>Do you use IPv6?</b> Only add the IPv6 addresses if your connection really uses IPv6. If it doesn't, IPv6 DNS settings can stop websites loading. If you're not sure, set IPv4 only. The app checks this for you.</div>
{f}</section>""")

    r, f = runner('The easy way', 3)
    out.append(f"""<section class="page inner">{r}
<h2>The easy way: Aegis DNS<span class="tagline">One click</span></h2>
<p class="lede">Aegis DNS is a small free app that does every step in this guide for you. It doesn't need installing, and it puts everything back the way it was when you turn it off.</p>
<div class="step noimg"><div class="num">1</div><div>
 <div class="kicker">Download it</div>
 <p>Go to <span class="link">{RELEASES}</span> and download <b>Aegis-DNS.zip</b> from the latest release. Right-click the zip, choose <span class="ui">Extract All</span>, then open the new folder.</p>
</div></div>
<div class="step noimg"><div class="num">2</div><div>
 <div class="kicker">Open the app</div>
 <p>Double-click <b>Aegis DNS.exe</b>. Click <span class="ui">Yes</span> when Windows asks for permission. The app needs it to change network settings.</p>
 <div class="note"><b>Blue “Windows protected your PC” box?</b> The app isn't signed with a paid certificate, so Windows doesn't recognise it yet. Click <span class="ui">More info</span>, then <span class="ui">Run anyway</span>.</div>
</div></div>
<div class="step noimg" style="padding-bottom:3mm"><div class="num">3</div><div>
 <div class="kicker">Turn on protection</div>
 <p>Click <span class="ui">Turn on protection</span>. After a few seconds the shield lights up and says <b>Protected by Quad9</b>.</p>
</div></div>
<div class="apps">
 <div><img class="app" src="{img('app-off')}"><div class="cap">Before: your internet provider's DNS.</div></div>
 <div><img class="app" src="{img('app-on')}"><div class="cap">After: Quad9, checked and encrypted.</div></div>
</div>
{f}</section>""")

    r, f = runner('The easy way', 4)
    out.append(f"""<section class="page inner">{r}
<h2>What the app does for you</h2>
<p class="lede">When you click Turn on protection, Aegis DNS:</p>
<div class="applist" style="margin-bottom:8mm">
 <div><b>Saves your current settings</b>So it can put them back exactly.</div>
 <div><b>Sets the Quad9 addresses</b>On every connected network, but not on VPNs.</div>
 <div><b>Adds IPv6 only if you use it</b>So websites keep loading.</div>
 <div><b>Encrypts your lookups</b>On Windows 11, and turns this off again if a network blocks it.</div>
 <div><b>Checks with Quad9</b>It asks Quad9 whether your lookups really reach it.</div>
 <div><b>Warns you about bypasses</b>Such as a VPN, or a browser using its own secure DNS.</div>
</div>
<div class="setgrid">
 <div><img class="app" src="{img('app-settings')}"><div class="cap">Click the gear at the top right to open Settings. These are on the General tab.</div></div>
 <div>
  <div class="opt"><h3>Encrypt my DNS</h3><p>On by default. Stops your internet provider seeing which websites you look up. Needs Windows 11.</p></div>
  <div class="opt"><h3>Keep me protected</h3><p>Starts with Windows and sits in the tray. If a new network or VPN switches DNS away from Quad9, it switches it back. Keep the app in the same folder.</p></div>
  <div class="opt"><h3>Quad9 service</h3><p><b>Standard</b> is the most private and right for most people. <b>Better streaming</b> also blocks harmful sites and can speed up video.</p></div>
  <div class="opt"><h3>Theme</h3><p><b>Match Windows</b> follows your Windows light or dark setting. Or pick <b>Light</b> or <b>Dark</b>.</p></div>
  <div class="opt"><h3>Check it's working</h3><p>The link at the bottom left opens <span class="link">on.quad9.net</span>, which confirms you're using Quad9.</p></div>
  <div class="opt"><h3>Turning it off</h3><p>Click <span class="ui">Turn off protection</span>. Your previous DNS settings come back exactly as they were.</p></div>
 </div>
</div>
{f}</section>""")

    r, f = runner('Privacy options', 5)
    out.append(f"""<section class="page inner">{r}
<h2>Extra privacy</h2>
<p class="lede">The Privacy tab has five more options. They're all off until you turn them on, and only apply while protection is on. Turning protection off puts everything back as it was.</p>
<div class="setgrid">
 <div><img class="app" src="{img('app-privacy')}"><div class="cap">Settings, Privacy tab.</div></div>
 <div>
  <div class="opt"><h3>Require encryption</h3><p>Never use unencrypted lookups, in Windows or in browsers. On networks that block encrypted DNS, such as some hotels, schools and offices, websites won't load until you turn it off.</p></div>
  <div class="opt"><h3>Stop DNS leaks</h3><p>Stops Windows sending lookups to other networks' DNS, and stops your PC announcing its name on local Wi-Fi. A very old printer or file share that only works by name may need it off.</p></div>
  <div class="opt"><h3>Set browsers to Quad9</h3><p>Chrome, Edge, Brave and Firefox use Quad9's encrypted DNS. They'll say they're “managed by your organisation”. That's expected.</p></div>
  <div class="opt"><h3>Random Wi-Fi address</h3><p>A different hardware address on each network, so networks can't recognise your PC. If Windows can't do it, the app uses the Wi-Fi driver, which briefly drops Wi-Fi when the address changes.</p></div>
  <div class="opt"><h3>Count blocked sites</h3><p>A <b>Blocked</b> tile shows how many dangerous sites Quad9 stopped. Click it to see the last five. While it's on, Windows keeps a log of the sites you look up.</p></div>
 </div>
</div>
<div style="margin-top:auto;margin-bottom:6mm" class="cols">
 <div class="card"><h3>Warnings</h3><p>The app also tells you if IPv6 privacy addresses are off, a saved Wi-Fi network gives away its name, or your PC's name includes your name. Click the banner to see what to do.</p></div>
 <div class="card"><h3>In the tray</h3><p>Minimising sends Aegis DNS to the tray, next to the clock. Click the shield icon to open it again.</p></div>
</div>
{f}</section>""")

    r, f = runner('Control Panel method', 6)
    out.append(f"""<section class="page inner">{r}
<h2>By hand: Control Panel</h2>
<p class="lede">Works on Windows 10 and Windows 11. The screenshots are from Windows 10; Windows 11 looks almost the same.</p>
<div class="step"><div class="num">1</div><div>
 <div class="kicker">Open your network adapters</div>
 <p>Press the <b>Windows key</b>, type <b>Control Panel</b> and open it.</p>
 <p>Choose <span class="ui">Network and Internet</span>, then <span class="ui">Network and Sharing Center</span>, then <span class="ui">Change adapter settings</span> on the left.</p>
 <div class="note"><b>Shortcut:</b> press <b>Windows + R</b>, type <span class="mono">ncpa.cpl</span> and press Enter to jump straight there.</div>
</div><div><img class="shot" src="{img('s1')}"><div class="cap">Search for Control Panel from the Start menu.</div></div></div>
<div class="step"><div class="num">2</div><div>
 <div class="kicker">Open the IPv4 settings</div>
 <p>Right-click the adapter you use to get online (usually <b>Ethernet</b> or <b>Wi-Fi</b>) and choose <span class="ui">Properties</span>.</p>
 <p>In the list, select <span class="ui">Internet Protocol Version 4 (TCP/IPv4)</span> and click <span class="ui">Properties</span>.</p>
</div><div><img class="shot" src="{img('s2')}"><div class="cap">Right-click your connected adapter.</div></div></div>
{f}</section>""")

    r, f = runner('Control Panel method', 7)
    out.append(f"""<section class="page inner">{r}
<div class="step"><div class="num">3</div><div>
 <div class="kicker">Enter the Quad9 addresses</div>
 <p>Select <span class="ui">Use the following DNS server addresses</span>.</p>
 <p>Enter <span class="addr">9.9.9.9</span> in <b>Preferred DNS server</b>.</p>
 <p>Enter <span class="addr">149.112.112.112</span> in <b>Alternate DNS server</b>.</p>
 <p>Leave the IP address section as it is.</p>
</div><div><img class="shot" src="{img('s3')}"><div class="cap">The IPv4 Properties window before changes.</div></div></div>
<div class="step"><div class="num">4</div><div>
 <div class="kicker">Save your settings</div>
 <p>Click <span class="ui">OK</span>, then <span class="ui">Close</span> on the adapter's Properties window. The change takes effect straight away.</p>
 <div class="note"><b>Tip:</b> the screenshot only shows the preferred server filled in. Fill in the alternate too, so you stay online if one server is unreachable.</div>
</div><div><img class="shot" src="{img('s4')}"><div class="cap">Quad9 entered. Click OK to save.</div></div></div>
{f}</section>""")

    r, f = runner('Finish & check', 8)
    out.append(f"""<section class="page inner">{r}
<div class="step noimg"><div class="num">5</div><div>
 <div class="kicker">Optional · add IPv6</div>
 <p>If your connection uses IPv6, repeat steps 2–4 but select <span class="ui">Internet Protocol Version 6 (TCP/IPv6)</span> instead. It has its own Properties window.</p>
 <table class="ad" style="margin:4mm 0 2mm"><thead><tr><th>Preferred DNS server</th><th>Alternate DNS server</th></tr></thead>
 <tbody><tr><td class="addr">2620:fe::fe</td><td class="addr">2620:fe::9</td></tr></tbody></table>
 <div class="warn"><b>Skip this if you're not sure.</b> If Windows doesn't have an IPv6 address, IPv6 DNS settings can stop websites loading.</div>
</div></div>
<div class="step noimg"><div class="num">6</div><div>
 <div class="kicker">Check it worked</div>
 <p>Open your web browser and go to <span class="link">on.quad9.net</span>. The page tells you whether your PC is using Quad9.</p>
 <p>If it says you're not, close and reopen your browser, or open Command Prompt and run <span class="mono">ipconfig /flushdns</span>, then try again.</p>
</div></div>
<div class="step noimg"><div class="num">↺</div><div>
 <div class="kicker">Change it back</div>
 <p>Repeat steps 1–2, choose <span class="ui">Obtain DNS server address automatically</span> and click <span class="ui">OK</span>. Do the same for IPv6 if you changed it.</p>
 <p>If you used the app, just click <span class="ui">Turn off protection</span>.</p>
</div></div>
<div style="margin-top:auto;margin-bottom:6mm">
<h3 style="margin-bottom:4mm">If something goes wrong</h3>
<div class="cols" style="grid-template-columns:1fr 1fr 1fr;gap:5mm">
 <div class="card"><h3>Websites won't load</h3><p>Your network may block outside DNS servers. This is common on work or school Wi-Fi. Set DNS back to automatic.</p></div>
 <div class="card"><h3>A safe site is blocked</h3><p>Quad9 blocks sites on threat lists. If one looks wrong, you can report it on Quad9's website.</p></div>
 <div class="card"><h3>It keeps changing back</h3><p>A VPN or a work-managed PC can override your DNS. In Aegis DNS, turn on <b>Keep me protected</b>.</p></div>
</div></div>
{f}</section>""")

    r, f = runner('Windows 11 Settings method', 9)
    out.append(f"""<section class="page inner">{r}
<h2>By hand: Windows 11 Settings</h2>
<p class="lede">The Settings app does the same job as the Control Panel method, and can also <b>encrypt</b> your DNS lookups so your internet provider can't read them.</p>
<ol class="list steps11" style="font-size:10.5pt">
 <li>Open <span class="ui">Settings</span> (Windows + I) and choose <span class="ui">Network &amp; internet</span>.</li>
 <li>Choose <span class="ui">Wi-Fi</span> or <span class="ui">Ethernet</span>. For Wi-Fi, open <span class="ui">Hardware properties</span>; for Ethernet, click your connection.</li>
 <li>Next to <b>DNS server assignment</b>, click <span class="ui">Edit</span>.</li>
 <li>Change <b>Automatic (DHCP)</b> to <b>Manual</b> and turn on <b>IPv4</b>.</li>
 <li>Preferred DNS: <span class="addr">9.9.9.9</span>. Set <b>DNS over HTTPS</b> to <b>On (automatic template)</b>.</li>
 <li>Alternate DNS: <span class="addr">149.112.112.112</span>. Set <b>DNS over HTTPS</b> to <b>On (automatic template)</b>.</li>
 <li>Only if you use IPv6: turn on <b>IPv6</b> and enter <span class="addr">2620:fe::fe</span> and <span class="addr">2620:fe::9</span> the same way.</li>
 <li>Click <span class="ui">Save</span>, then check at <span class="link">on.quad9.net</span>.</li>
</ol>
<div style="margin-top:auto;margin-bottom:6mm">
<div class="cols">
 <div class="card"><h3>Prefer it done for you?</h3><p>The Aegis DNS app does all of this in one click, including encryption, and checks it worked. See pages 3–5.</p></div>
 <div class="card"><h3>Why encrypt DNS?</h3><p>Normal DNS lookups travel as plain text, so your internet provider can see which sites you look up. DNS over HTTPS hides them.</p></div>
</div>
<p style="font-size:8pt;color:{t['mute']};margin-top:6mm">Aegis DNS is an independent project and isn't made by or affiliated with Quad9.</p>
</div>
{f}</section>""")
    return out

def main():
    html = (f"<!DOCTYPE html><html lang='en-GB'><head><meta charset='utf-8'><title>Aegis DNS – Switch your PC to Quad9 DNS</title>"
            f"<style>{CSS}</style></head><body>{''.join(pages())}</body></html>")
    out = ROOT / 'guide.html'
    out.write_text(html, encoding='utf-8')
    print('wrote', out)
    if '--pdf' in sys.argv:
        chrome = next((c for c in ('google-chrome', 'chromium', 'chromium-browser', 'chrome') if shutil.which(c)), None)
        if not chrome:
            sys.exit('Chrome not found: open guide.html in Chrome and print it to PDF (A4, no margins, background graphics on).')
        subprocess.run([chrome, '--headless', '--no-sandbox', '--disable-gpu', '--no-pdf-header-footer',
                        f'--print-to-pdf={PDF}', out.as_uri()], check=True)
        print('wrote', PDF)

if __name__ == '__main__':
    main()
