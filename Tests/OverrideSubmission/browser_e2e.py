import json, urllib.request, tempfile, os
from playwright.sync_api import sync_playwright
posts=lambda: json.load(urllib.request.urlopen("http://localhost:8767/_posts"))
reset=lambda: urllib.request.urlopen("http://localhost:8767/_reset")
fails=0
def check(n,c,d=""):
    global fails; fails+=0 if c else 1; print(("PASS " if c else "FAIL ")+n+("" if c else "  -> "+str(d)[:300]))
pdf=tempfile.NamedTemporaryFile(suffix=".pdf",delete=False); pdf.write(b"%PDF-1.4 "+b"A"*2000); pdf.close()
with sync_playwright() as p:
    b=p.chromium.launch()
    def fresh(w=1280,h=900):
        reset(); pg=b.new_page(viewport={"width":w,"height":h}); errs=[]; pg.on("pageerror",lambda e: errs.append(str(e))); pg.goto("http://localhost:8767/form"); pg.wait_for_timeout(500); pg.errs=errs; return pg
    dlg=lambda pg: pg.locator(".ac-overlay:not([hidden])").count()
    # 1) invalid: all required-field messages, no dialog, no request
    pg=fresh(); pg.click("text=Submit Override Request"); pg.wait_for_timeout(400)
    msgs=[t.strip() for t in pg.locator(".field-validation-error").all_inner_texts()]
    check("empty form: clear validation messages are shown", "Please state the reason for this override." in msgs and "Enter the detailed justification for this override." in msgs and "Requested quantity must be greater than zero." in msgs, msgs)
    check("empty form: NO confirmation popup and NO request is sent", dlg(pg)==0 and len(posts())==0)
    check("no JavaScript errors on the page", pg.errs==[], pg.errs)
    pg.screenshot(path="./shot_invalid.png",full_page=True)
    # 2) station validation inside the form (client side)
    pg.evaluate("(()=>{const s=document.querySelector('[name=StationId]'); s.innerHTML='<option value=0>--</option>'; s.value='0';})()")
    pg.click("text=Submit Override Request"); pg.wait_for_timeout(300)
    check("station 0 -> station message shown client-side", "Select the relevant station." in [t.strip() for t in pg.locator("[data-valmsg-for=StationId]").all_inner_texts()])
    # 3) too-short justification
    pg=fresh(); pg.select_option("[name=Reason]","Medical emergency"); pg.fill("[name=DetailedJustification]","short"); pg.fill("[name=RequestedQuantity]","40"); pg.click("text=Submit Override Request"); pg.wait_for_timeout(300)
    check("justification < 10 chars -> length message, no popup", "The justification must be between 10 and 5,000 characters." in [t.strip() for t in pg.locator("[data-valmsg-for=DetailedJustification]").all_inner_texts()] and dlg(pg)==0)

    # 4) valid: confirm flow
    pg=fresh()
    pg.select_option("[name=Reason]","Medical emergency")
    pg.fill("[name=DetailedJustification]","Ambulance transfer for a critical patient; the vehicle must refuel before the window ends.")
    pg.fill("[name=RequestedQuantity]","40.00"); pg.set_input_files("#SupportingDocuments", pdf.name)
    pg.evaluate("document.activeElement && document.activeElement.blur()"); pg.wait_for_timeout(300)
    pg.click("text=Submit Override Request"); pg.wait_for_timeout(350)
    t=pg.locator(".ac-dialog").inner_text()
    check("valid form: confirmation popup appears with request + vehicle", dlg(pg)==1 and "Submit override request?" in t and "request for AA 2-45678" in t and "Vehicle AA 2-45678" in t and "will not be able to edit" in t, t)
    pg.screenshot(path="./shot_confirm.png")
    check("popup open: nothing has been sent yet", len(posts())==0)
    pg.click(".ac-cancel"); pg.wait_for_timeout(300)
    check("Cancel: no request sent, form data kept", len(posts())==0 and pg.input_value("[name=RequestedQuantity]")=="40.00")
    pg.click("text=Submit Override Request"); pg.wait_for_timeout(300)
    # rapid double click on Confirm + loading state captured at unload
    pg.evaluate("""window.addEventListener('pagehide',()=>{const c=document.querySelector('.ac-confirm');sessionStorage.setItem('snap',JSON.stringify({text:c&&c.textContent,disabled:c&&c.disabled,spinner:!!document.querySelector('.ac-confirm .ac-spinner')}))})""")
    pg.evaluate("document.querySelector('.ac-confirm').click(); document.querySelector('.ac-confirm').click();")
    pg.wait_for_selector("#done"); pg.wait_for_timeout(300)
    snap=json.loads(pg.evaluate("sessionStorage.getItem('snap')"))
    check("Confirm: loading indicator shown and buttons locked while processing", snap["spinner"] and snap["disabled"] and "Submitting" in snap["text"], snap)
    P=posts(); check("double-click on Confirm -> exactly ONE request", len(P)==1, len(P))
    f=P[0]["fields"]
    check("posted to /Override/SubmitDraft (the SUBMIT action, not SaveDraft)", P[0]["path"]=="/Override/SubmitDraft", P[0]["path"])
    check("station, vehicle, token, reason, justification, quantity all submitted", f["StationId"]=="2" and f["VehicleId"]=="5" and len(f["SubmissionToken"])==36 and f["Reason"]=="Medical emergency" and f["DetailedJustification"].startswith("Ambulance") and f["RequestedQuantity"]=="40.00", f)
    check("supporting document uploaded intact (name + 2009 bytes)", P[0]["files"]==[{"field":"SupportingDocuments","name":os.path.basename(pdf.name),"size":2009}], P[0]["files"])
    check("antiforgery token field is submitted", "__RequestVerificationToken" in f)

    # 5) save-draft path
    pg=fresh(); pg.select_option("[name=Reason]","Government duty"); pg.fill("[name=DetailedJustification]","Official duty travel requiring an early refill of the vehicle."); pg.fill("[name=RequestedQuantity]","15")
    pg.evaluate("document.activeElement && document.activeElement.blur()"); pg.wait_for_timeout(200)
    pg.click("text=Save draft"); pg.wait_for_timeout(300); t=pg.locator(".ac-dialog").inner_text()
    check("Save draft: 'Save changes?' popup", "Save changes?" in t, t); pg.click(".ac-confirm"); pg.wait_for_selector("#done")
    check("Save draft posts to /Override/SaveDraft", posts()[0]["path"]=="/Override/SaveDraft" and len(posts())==1, posts())
    # 6) mobile
    pg=fresh(390,844); pg.click("text=Submit Override Request"); pg.wait_for_timeout(300); pg.screenshot(path="./shot_mobile_invalid.png",full_page=True)
    b.close()
print("\n"+("ALL PASSED" if not fails else f"{fails} FAILED"))
