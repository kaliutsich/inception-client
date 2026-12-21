#!/usr/bin/env python3
"""Client UI against the actual Client API and local Discovery fixture, no live websites."""
import os
from playwright.sync_api import sync_playwright, expect
BASE=os.getenv('INCEPTION_UI_TEST_BASE','http://127.0.0.1:18080')
with sync_playwright() as pw:
    browser=pw.chromium.launch(executable_path=os.getenv('TEST_CHROMIUM_PATH') or None,args=['--no-sandbox'])
    page=browser.new_page()
    errors=[]
    page.on('pageerror',lambda e:errors.append(str(e)))
    page.goto(BASE)
    expect(page.locator('#status')).to_have_text('Ready.')
    page.locator('#vacancies-tab').click()
    expect(page.locator('#vacancy-rows tr')).to_have_count(50)
    expect(page.locator('#vacancy-page')).to_have_text('Page 1 · 50 vacancies')
    expect(page.locator('#vacancy-prev')).to_be_disabled()
    page.locator('#vacancy-next').click()
    expect(page.locator('#vacancy-rows tr')).to_have_count(3)
    expect(page.locator('#vacancy-page')).to_have_text('Page 2 · 3 vacancies')
    expect(page.locator('#vacancy-next')).to_be_disabled()
    page.locator('#vacancy-prev').click()
    expect(page.locator('#vacancy-page')).to_have_text('Page 1 · 50 vacancies')
    page.locator('#vacancy-page-size').select_option('25')
    expect(page.locator('#vacancy-rows tr')).to_have_count(25)
    row=page.locator('#vacancy-rows tr').filter(has_text='Software Architect 1').first
    expect(row.locator('a').last).to_have_attribute('href','https://example.com/apply/1')
    # The change event itself sends an HTTP request with optimistic concurrency.
    with page.expect_response(lambda response:'/api/vacancies/001/status' in response.url and response.request.method=='POST') as pending:
        row.locator('select').select_option('in progress')
    response=pending.value
    assert response.status==200 and response.request.post_data_json=={'status':'in progress','expectedStatus':'to process'}
    expect(page.locator('#status')).to_have_text('Vacancy status updated.')
    page.locator('#vacancy-filter').select_option('in progress')
    expect(page.locator('#vacancy-rows tr')).to_have_count(1)
    expect(page.locator('#vacancy-rows tr').first).to_contain_text('Software Architect 1')
    page.reload()
    expect(page.locator('#status')).to_have_text('Ready.')
    page.locator('#vacancies-tab').click()
    expect(page.locator('#vacancy-rows tr').first.locator('select')).to_have_value('in progress')
    expect(page.locator('#status')).to_have_text('Ready.')
    page.locator('#statistics-tab').click()
    expect(page.locator('#general-queue-length')).to_have_text('—')
    page.locator('#statistics-refresh').click()
    expect(page.locator('#unique-hostnames')).to_have_text('321')
    expect(page.locator('#vacancy-queue-length')).to_have_text('42')
    expect(page.locator('#vacancy-probe-count')).to_have_count(0)
    expect(page.locator('#vacancy-page-count')).to_have_count(0)
    assert not errors,errors
    browser.close()
print('Client browser checks passed: pagination, filtering, Apply URL, status change, reload, manual statistics refresh')
