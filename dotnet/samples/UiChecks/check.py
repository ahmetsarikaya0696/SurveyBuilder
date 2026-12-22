import os
from playwright.sync_api import sync_playwright, expect
with sync_playwright() as p:
    browser = p.chromium.launch(executable_path=os.getenv("CHROMIUM"), args=["--no-sandbox"])
    tab = browser.new_page()
    tab.set_default_timeout(8000)
    tab.on('console', lambda m: print(m.text[:240]))
    tab.on('pageerror', lambda e: print(e))
    base = "http://127.0.0.1:5187/portal/"
    assert tab.goto(base+"editor").ok
    expect(tab.locator(".workbench.connected")).to_be_visible()
    expect(tab.locator("#field-search.host-control")).to_be_visible()
    assert tab.locator('script[src*="blazor.server"]').count()==1
    tab.fill("#field-search","zzzz")
    expect(tab.locator(".fields button")).to_have_count(0)
    tab.fill("#field-search","Answer")
    expect(tab.locator(".fields button")).to_have_count(1)
    print("PASS editor")
    assert tab.goto(base+"form").ok
    tab.fill(".custom-input","A")
    tab.get_by_text("İleri",exact=True).click()
    expect(tab.locator("label")).to_have_text("last")
    tab.fill(".custom-input","B")
    tab.get_by_text("Geri",exact=True).click()
    expect(tab.locator(".custom-input")).to_have_value("A")
    tab.get_by_text("İleri",exact=True).click()
    expect(tab.locator(".custom-input")).to_have_value("B")
    tab.get_by_text("Kaydet",exact=True).click()
    expect(tab.locator('[role=status]')).to_have_text("Cevabınız kaydedildi.")
    print("PASS templates, navigation, submit")
    browser.close()
