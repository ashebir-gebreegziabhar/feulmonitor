import json, urllib.request
from playwright.sync_api import sync_playwright
BASE="http://localhost:8766/index.html"
def posts(): return json.load(urllib.request.urlopen("http://localhost:8766/_posts"))
def reset(): urllib.request.urlopen("http://localhost:8766/_reset")
results=[]
def check(name, cond, extra=""):
    results.append((name,bool(cond))); print(("PASS " if cond else "FAIL ")+name+(("  -> "+str(extra)) if extra and not cond else ""))

with sync_playwright() as p:
    b=p.chromium.launch()
    def fresh(w=1280,h=800):
        reset(); pg=b.new_page(viewport={"width":w,"height":h}); pg.goto(BASE); pg.wait_for_timeout(300); return pg
    dlg=lambda pg: pg.locator(".ac-overlay:not([hidden]) .ac-dialog")

    # --- DELETE: shows red dialog w/ subject + note; Cancel => nothing posted
    pg=fresh(); pg.click("#delBtn"); pg.wait_for_timeout(300)
    d=dlg(pg)
    check("delete: dialog appears", d.count()==1)
    txt=d.inner_text()
    check("delete: title/message/subject/note", "Delete station?" in txt and "delete Legehida Station? This action cannot be undone." in txt and "no operational data" in txt, txt)
    check("delete: red tone", "ac-tone-danger" in pg.locator(".ac-overlay").get_attribute("class"))
    check("delete: Cancel is focused by default (safe default)", pg.evaluate("document.activeElement.classList.contains('ac-cancel')"))
    pg.click(".ac-cancel"); pg.wait_for_timeout(400)
    check("delete: Cancel => dialog closed, NO request sent", dlg(pg).count()==0 and len(posts())==0, posts())
    # Esc and backdrop
    pg.click("#delBtn"); pg.wait_for_timeout(250); pg.keyboard.press("Escape"); pg.wait_for_timeout(400)
    check("delete: Esc cancels, nothing sent", dlg(pg).count()==0 and len(posts())==0)
    pg.click("#delBtn"); pg.wait_for_timeout(250); pg.mouse.click(5,5); pg.wait_for_timeout(400)
    check("delete: backdrop click cancels, nothing sent", dlg(pg).count()==0 and len(posts())==0)
    # Confirm => exactly one POST, loading state, double-click safe
    pg.click("#delBtn"); pg.wait_for_timeout(250)
    pg.screenshot(path="./shot_delete.png")
    pg.evaluate("""window.addEventListener('pagehide',()=>{const o=document.querySelector('.ac-overlay');const c=document.querySelector('.ac-confirm');
        sessionStorage.setItem('snap',JSON.stringify({busy:o&&o.classList.contains('ac-busy'),disabled:c&&c.disabled,text:c&&c.textContent,spinner:!!document.querySelector('.ac-confirm .ac-spinner'),formLocked:document.getElementById('del').dataset.acSubmitting,btnDisabled:document.getElementById('delBtn').disabled}))})""")
    pg.evaluate("document.querySelector('.ac-confirm').click()")
    pg.wait_for_selector("#done")
    snap=json.loads(pg.evaluate("sessionStorage.getItem('snap')"))
    check("delete: loading state shown while processing (spinner, 'Deleting…', buttons disabled)", snap['busy'] and snap['disabled'] and snap['spinner'] and 'Deleting' in snap['text'], snap)
    check("delete: original form locked against re-submit", snap['formLocked']=='1' and snap['btnDisabled'], snap)
    check("delete: confirm => exactly ONE POST to /Stations/Delete/5", len(posts())==1 and posts()[0]['path']=="/Stations/Delete/5", posts())
    check("delete: antiforgery token field submitted", posts()[0]['body'].get('__RequestVerificationToken')==['tok'])

    # --- double submit: rapid double click on confirm and on original button
    pg=fresh(); pg.click("#delBtn"); pg.wait_for_timeout(250)
    pg.evaluate("document.querySelector('.ac-confirm').click(); document.querySelector('.ac-confirm').click();")
    pg.wait_for_selector("#done"); pg.wait_for_timeout(300)
    check("double-click confirm => still ONE POST", len(posts())==1, len(posts()))

    # --- Toggle wording is state aware
    pg=fresh(); pg.click("#togBtn"); pg.wait_for_timeout(250); t=dlg(pg).inner_text()
    check("deactivate: warning wording", "Deactivate?" in t and "deactivate Legehida Station" in t and "ac-tone-warning" in pg.locator(".ac-overlay").get_attribute("class"), t)
    pg.click(".ac-cancel"); pg.wait_for_timeout(300)
    pg.click("#actBtn"); pg.wait_for_timeout(250); t=dlg(pg).inner_text()
    check("activate: green wording", "Activate?" in t and "ac-tone-success" in pg.locator(".ac-overlay").get_attribute("class"), t)

    # --- Approve w/ validation: empty remarks must block BEFORE any dialog
    pg=fresh(); pg.click("#apprBtn"); pg.wait_for_timeout(300)
    check("approve: native validation blocks, no dialog, no request", dlg(pg).count()==0 and len(posts())==0)
    pg.fill("#notes","Approved for emergency"); pg.click("#apprBtn"); pg.wait_for_timeout(250)
    t=dlg(pg).inner_text()
    check("approve: green dialog w/ reference + plate", "Approve request?" in t and "OVR-REQ-0007 (AA 2-45678)" in t and "ac-tone-success" in pg.locator(".ac-overlay").get_attribute("class"), t)
    pg.click(".ac-confirm"); pg.wait_for_selector("#done")
    check("approve: confirmed => POST carries remarks", len(posts())==1 and posts()[0]['body']['reviewNotes']==['Approved for emergency'] and posts()[0]['path']=="/Override/Approve", posts())

    # --- Reject / Cancel
    pg=fresh(); pg.click("#rejBtn"); pg.wait_for_timeout(250); t=dlg(pg).inner_text()
    check("reject: dialog text", "Reject request?" in t and "reject request OVR-REQ-0007" in t, t)
    pg.click(".ac-cancel"); pg.wait_for_timeout(300)
    pg.click("#canBtn"); pg.wait_for_timeout(250); t=dlg(pg).inner_text()
    check("cancel request: 'No, keep it' / 'Yes, cancel it'", "No, keep it" in t and "Yes, cancel it" in t, t)
    pg.click(".ac-cancel"); pg.wait_for_timeout(300)
    check("reject/cancel dialogs dismissed => nothing sent", len(posts())==0)

    # --- Submit-button identity (formaction + name/value) preserved after confirmation
    pg=fresh(); pg.click("#submitBtn"); pg.wait_for_timeout(250); t=dlg(pg).inner_text()
    check("override submit: wording", "Submit override request?" in t and "request OVR-REQ-0009" in t and "will not be able to edit" in t and "Vehicle AA 2-45678" in t, t)
    pg.click(".ac-confirm"); pg.wait_for_selector("#done")
    check("override submit: goes to /Override/SubmitDraft with intent=submit", len(posts())==1 and posts()[0]['path']=="/Override/SubmitDraft" and posts()[0]['body']['intent']==['submit'], posts())
    pg=fresh(); pg.click("#saveBtn"); pg.wait_for_timeout(250); t=dlg(pg).inner_text()
    check("save draft: 'Save changes?'", "Save changes?" in t, t); pg.click(".ac-confirm"); pg.wait_for_selector("#done")
    check("save draft: posts to /Override/SaveDraft intent=save", posts()[0]['path']=="/Override/SaveDraft" and posts()[0]['body']['intent']==['save'], posts())

    # --- POS payment with summary line
    pg=fresh(); pg.click("#posBtn"); pg.wait_for_timeout(250); t=dlg(pg).inner_text()
    check("payment: confirm payment + payable + method", "Confirm payment?" in t and "Payable: 1,250.00 · Telebirr (Mobile)" in t, t)
    pg.click(".ac-cancel"); pg.wait_for_timeout(300); check("payment: cancel sends nothing", len(posts())==0)

    # --- subject-from fields, create vs update inference
    pg=fresh(); pg.click("#catBtn"); pg.wait_for_timeout(250); t=dlg(pg).inner_text()
    check("update via id field: Update information?", "Update information?" in t, t); pg.click(".ac-cancel"); pg.wait_for_timeout(300)
    pg.click("#catNewBtn"); pg.wait_for_timeout(250); t=dlg(pg).inner_text()
    check("create with subject-from field", "Add category?" in t and "add the category Bus?" in t, t); pg.click(".ac-cancel"); pg.wait_for_timeout(300)
    pg.click("#updBtn"); pg.wait_for_timeout(250); t=dlg(pg).inner_text(); check("edit POST => update wording", "Update information?" in t and "Are you sure you want to update this information?" in t, t); pg.click(".ac-cancel"); pg.wait_for_timeout(300)
    pg.click("#sfinBtn"); pg.wait_for_timeout(250); t=dlg(pg).inner_text(); check("service charge/tax config: custom save wording", "Save configuration?" in t and "never changed" in t, t); pg.click(".ac-cancel"); pg.wait_for_timeout(300)

    # --- Logout
    pg=fresh(); pg.click("#logoutBtn"); pg.wait_for_timeout(250); t=dlg(pg).inner_text()
    check("logout: 'Are you sure you want to log out?'", "Log out?" in t and "Are you sure you want to log out?" in t, t)
    pg.click(".ac-cancel"); pg.wait_for_timeout(300); check("logout: cancel stays signed in (no request)", len(posts())==0)

    # --- Excluded forms submit directly (no prompt)
    pg=fresh(); pg.click("#loginBtn"); pg.wait_for_selector("#done")
    check("login: no popup, posts directly", len(posts())==1 and posts()[0]['path']=="/Account/Login")
    pg=fresh(); pg.click("#searchBtn"); pg.wait_for_selector("#done")
    check("search form: no popup, posts directly", len(posts())==1 and posts()[0]['path']=="/Override/SearchVehicle")

    # --- Link confirm (report export)
    pg=fresh(); pg.click("#export"); pg.wait_for_timeout(250); t=dlg(pg).inner_text()
    check("export link: generate wording w/ subject", "Generate?" in t and "generate the Excel report using the current filters?" in t, t)
    pg.click(".ac-cancel"); pg.wait_for_timeout(300); check("export cancel: stays on page", pg.url.endswith("index.html"))
    pg.click("#export"); pg.wait_for_timeout(250)
    with pg.expect_navigation(): pg.click(".ac-confirm")
    check("export confirm: navigates to file", "export.txt" in pg.url, pg.url)

    # --- Flash toasts
    pg=fresh(); pg.wait_for_timeout(500)
    toasts=pg.locator(".ac-toast")
    check("flash: success + error toasts rendered, hidden carriers removed", toasts.count()==2 and pg.locator("[data-flash-type]").count()==0)
    pg.screenshot(path="./shot_toasts.png")

    # --- Keyboard: focus trap + Enter on confirm
    pg=fresh(); pg.click("#apprBtn") if False else None
    pg.click("#togBtn"); pg.wait_for_timeout(250)
    pg.keyboard.press("Tab"); pg.keyboard.press("Tab"); pg.keyboard.press("Tab")
    check("focus trap keeps focus inside dialog", pg.evaluate("document.activeElement.closest('.ac-dialog')!==null"))

    # --- back/forward cache restore is handled (state resets) / re-open after cancel works repeatedly
    pg=fresh()
    for i in range(3):
        pg.click("#delBtn"); pg.wait_for_timeout(250); pg.click(".ac-cancel"); pg.wait_for_timeout(100)
    pg.click("#delBtn"); pg.wait_for_timeout(300)
    check("rapid cancel/reopen: dialog still shows (no hide-timer race)", dlg(pg).count()==1)

    # --- responsive screenshots
    for name,w,h in [("mobile",390,844),("tablet",820,1000)]:
        pg=fresh(w,h); pg.click("#delBtn"); pg.wait_for_timeout(350); pg.screenshot(path=f"./shot_{name}.png")
        box=pg.locator(".ac-dialog").bounding_box()
        check(f"{name}: dialog fits viewport width", box and box['x']>=0 and box['x']+box['width']<=w+1, box)
    b.close()
print(f"\n{sum(1 for _,ok in results if ok)}/{len(results)} passed")
