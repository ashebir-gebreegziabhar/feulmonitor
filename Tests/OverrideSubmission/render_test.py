import requests, re, uuid
B="http://127.0.0.1:5098"; fails=0
def check(n,c,d=""):
    global fails; fails+=0 if c else 1; print(("PASS " if c else "FAIL ")+n+("" if c else "  -> "+str(d)[:200]))
html=requests.get(B+"/Override/Request?vehicleId=5").text
open('rendered.html','w').write(html)
forms=re.findall(r'<form\b[^>]*>',html)
check("exactly one main <form>, posting multipart to SaveDraft", len(forms)==1 and 'enctype="multipart/form-data"' in forms[0] and 'action="/Override/SaveDraft"' in forms[0] and 'method="post"' in forms[0], forms)
check("form carries confirm-dialog subject/detail attributes", 'data-confirm-subject="request for AA 2-45678"' in forms[0] and 'data-confirm-detail="Vehicle AA 2-45678"' in forms[0], forms[0])
check("antiforgery token rendered inside the form", html.index('__RequestVerificationToken')>html.index('<form') and html.index('__RequestVerificationToken')<html.index('</form>'))
tok=re.search(r'name="SubmissionToken"[^>]*value="([^"]+)"',html) or re.search(r'value="([^"]+)"[^>]*name="SubmissionToken"',html)
check("one-time SubmissionToken hidden field present & is a non-empty GUID", tok and uuid.UUID(tok.group(1)).int!=0, tok and tok.group(1))
sel=re.search(r'<select[^>]*name="StationId"[^>]*>.*?</select>',html,re.S).group(0)
inside=html.index(sel)>html.index('<form') and html.index(sel)<html.index('</form>')
check("Station select is INSIDE the form (no stray form= linkage)", inside and ' form="' not in sel, sel[:120])
check("Station select has unobtrusive validation (data-val-range, message)", 'data-val="true"' in sel and 'data-val-range="Select the relevant station."' in sel and 'data-val-range-min="1"' in sel, sel[:300])
check("Station options rendered, latest-refill station preselected", '<option selected="selected" value="2">Bole Station</option>' in sel, sel)
for fld,msg in (("Reason","Please state the reason for this override."),("DetailedJustification","Enter the detailed justification for this override."),("RequestedQuantity","Requested quantity must be greater than zero.")):
    tag=re.search(r'<(?:select|textarea|input)[^>]*name="%s"[^>]*>'%fld,html).group(0)
    check(f"{fld}: client-side rule + message wired (data-val)", 'data-val="true"' in tag and msg in tag, tag[:260])
check("validation message placeholders exist for each field", all(f'data-valmsg-for="{f}"' in html for f in ("StationId","Reason","DetailedJustification","RequestedQuantity")))
check("empty validation summary is rendered hidden-by-class (CSS hides it)", 'validation-summary-valid' in html)
check("submit button reads 'Submit Override Request' and targets SubmitDraft", re.search(r'formaction="/Override/SubmitDraft"[^>]*>.*?Submit Override Request',html,re.S) is not None)
check("upload limits text corrected (5 per upload, 10 per request)", "5 files per upload and 10 files per request" in html)
check("no nested forms (HTML-invalid) around the main form", html.count('<form')==1)
check("server-only values not emitted as editable fields", 'name="PlateNumber"' not in html and 'name="VehicleCategoryName"' not in html)

print("\n--- duplicate-draft mechanism: re-rendering after a failure ---")
post={"VehicleId":"5","StationId":"2","Reason":"Medical emergency","DetailedJustification":"x"*20,"RequestedQuantity":"10","OverrideRequestId":"","SubmissionToken":"11111111-2222-3333-4444-555555555555"}
old=requests.post(B+"/old",data=post).text
v=re.search(r'name="OverrideRequestId"[^>]*value="([^"]*)"',old) or re.search(r'value="([^"]*)"[^>]*name="OverrideRequestId"',old)
print("   OLD flow: controller set model.OverrideRequestId=123 (a draft now exists); hidden field re-rendered as:",repr(v.group(1) if v else None))
check("OLD behaviour confirmed: stale ModelState hides the new id -> retry would create a SECOND draft", v is not None and v.group(1)=="")
new=requests.post(B+"/new",data=post).text
t=re.search(r'name="SubmissionToken"[^>]*value="([^"]+)"',new) or re.search(r'value="([^"]+)"[^>]*name="SubmissionToken"',new)
check("NEW flow: the same token is re-rendered, so a retry is recognised as the same submission", t and t.group(1)=="11111111-2222-3333-4444-555555555555", t and t.group(1))
check("NEW flow: server error message is shown in the validation summary", "Station stamp missing" in new and 'validation-summary-errors' in new)
post2=dict(post); post2["SubmissionToken"]="00000000-0000-0000-0000-000000000000"
exp=requests.post(B+"/new",data=post2).text
t2=re.search(r'name="SubmissionToken"[^>]*value="([^"]+)"',exp) or re.search(r'value="([^"]+)"[^>]*name="SubmissionToken"',exp)
check("expired form (empty token) is re-issued a fresh token on re-render", t2 and t2.group(1)!="00000000-0000-0000-0000-000000000000", t2 and t2.group(1))
print("\n"+("ALL PASSED" if not fails else f"{fails} FAILED"))
