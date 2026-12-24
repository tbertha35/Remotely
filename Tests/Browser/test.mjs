// Runs the published server, then goes through the site in Chrome like a new user would.
// Fails if a page doesn't work, or if the browser reports an error, such as a blocked script.
// Usage: node test.mjs <folder with the published server>
import { spawn } from "node:child_process";
import { createHmac } from "node:crypto";
import { mkdtempSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { chromium } from "playwright-core";

const url = "http://localhost:5080";
const email = "admin@example.com";
const password = "Correct-Horse-Battery-1";
const serverDir = process.argv[2];
const errors = [];
let step = "Starting";

function check(condition, message) {
    if (!condition) {
        throw new Error(message);
    }
}

function getCode(base32Key) {
    const bits = [...base32Key.replaceAll(" ", "").toUpperCase()]
        .map(x => "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".indexOf(x).toString(2).padStart(5, "0"))
        .join("");
    const key = Buffer.from(bits.match(/.{8}/g).map(x => parseInt(x, 2)));
    const counter = Buffer.alloc(8);
    counter.writeBigInt64BE(BigInt(Math.floor(Date.now() / 30_000)));
    const hash = createHmac("sha1", key).update(counter).digest();
    const number = hash.readUInt32BE(hash.at(-1) & 0xf) & 0x7fffffff;
    return `${number % 1_000_000}`.padStart(6, "0");
}

let output = "";
const server = spawn("dotnet", ["Remotely_Server.dll"], {
    cwd: serverDir,
    env: {
        ...process.env,
        ASPNETCORE_ENVIRONMENT: "Production",
        ASPNETCORE_URLS: url,
        Remotely_ConnectionStrings__SQLite: `Data Source=${join(mkdtempSync(join(tmpdir(), "remotely-")), "test.db")}`
    }
});
server.stdout.on("data", x => output += x);
server.stderr.on("data", x => output += x);

let browser;
let page;
try {
    for (let i = 0; ; i++) {
        try {
            if ((await fetch(`${url}/api/healthcheck`)).ok) {
                break;
            }
        } catch { }
        check(i < 60 && server.exitCode === null, "The server didn't start.");
        await new Promise(x => setTimeout(x, 500));
    }

    browser = await chromium.launch({ channel: "chrome" });
    const context = await browser.newContext();
    context.setDefaultTimeout(15_000);
    page = await context.newPage();
    page.on("console", x => {
        if (x.type() === "error") {
            errors.push(`${step}: ${x.text()} (${x.location().url})`);
        }
    });
    page.on("pageerror", x => errors.push(`${step}: ${x}`));

    const input = name => page.locator(`[name="Input.${name}"]`);
    const submit = () => page.locator("form button[type=submit]").last().click();

    step = "Register";
    await page.goto(`${url}/Account/Register`);
    await input("Email").fill(email);
    await input("Password").fill(password);
    await input("ConfirmPassword").fill(password);
    await page.getByRole("button", { name: "Register" }).click();
    await page.waitForURL(x => !x.pathname.startsWith("/Account/Register"));

    step = "Log in";
    if (!(await context.cookies()).some(x => x.name.includes("Identity.Application"))) {
        await page.goto(`${url}/Account/Login`);
        await input("Email").fill(email);
        await input("Password").fill(password);
        await page.getByRole("button", { name: "Log in" }).click();
        await page.waitForURL(x => !x.pathname.startsWith("/Account/Login"));
    }

    step = "Ask for 2FA";
    await page.goto(url);
    await page.getByRole("button", { name: "Enable 2FA" }).click();
    await page.waitForURL("**/Account/Manage/**");

    step = "Set up 2FA";
    await page.goto(`${url}/Account/Manage/EnableAuthenticator`);
    check(await page.locator("img[alt='QR code']").evaluate(x => x.naturalWidth > 0), "The QR code didn't load.");
    const key = await page.locator("kbd").innerText();
    await input("Code").fill(getCode(key));
    await page.getByRole("button", { name: "Verify" }).click();
    await page.locator(".recovery-code").first().waitFor();

    const pages = {
        "/": "Device Group",
        "/downloads": "Portable Instant Support",
        "/deploy": "New Commands",
        "/device-details": "Go",
        "/user-options": "User Options",
        "/manage-organization": "Organization",
        "/branding": "Reset",
        "/server-logs": "Download Logs",
        "/server-config": "SMTP Password",
        "/about": "Version",
        "/credits": "Credits",
        "/Account/Manage": "Profile",
        "/Account/Manage/TwoFactorAuthentication": "Reset authenticator app"
    };
    for (const [path, text] of Object.entries(pages)) {
        step = `Open ${path}`;
        await page.goto(url + path);
        await page.locator("body", { hasText: text }).waitFor();
        await page.waitForLoadState("networkidle");
        check(!await page.locator("#blazor-error-ui").isVisible(), "The page crashed.");
    }

    step = "Unlock scripts";
    await page.goto(`${url}/scripts`);
    const code = page.getByLabel("Authenticator code");
    await code.waitFor();
    check(!(await page.locator("body").innerText()).includes("Saved Scripts"), "Scripts were shown without a code.");
    const wrongCode = `${(Number(getCode(key)) + 500_000) % 1_000_000}`.padStart(6, "0");
    await code.fill(wrongCode);
    await page.getByRole("button", { name: "Unlock" }).click();
    await page.getByRole("alert").filter({ hasText: "incorrect" }).waitFor();
    await code.fill(getCode(key));
    await page.getByRole("button", { name: "Unlock" }).click();
    await page.getByText("Saved Scripts").first().waitFor();

    step = "Unlock terminal";
    await page.goto(url);
    await page.locator(".terminal-button").first().click();
    await code.fill(getCode(key));
    await page.getByRole("button", { name: "Unlock" }).click();
    await page.locator(".terminal-window").waitFor();

    step = "Save email password";
    const field = label => page.locator(".form-group", { has: page.getByText(label, { exact: true }) }).locator("input");
    await page.goto(`${url}/server-config`);
    await field("SMTP Username").fill("me");
    await field("SMTP Password").fill("email-password");
    await field("SMTP Password").press("Tab");
    await page.locator("#saveButton").click();
    await page.getByText("Configuration saved.").first().waitFor();
    await page.goto(`${url}/server-config`);
    await page.locator("input[placeholder*='Leave blank']").waitFor();
    check(await field("SMTP Password").inputValue() === "", "The email password was sent to the browser.");

    step = "Open the viewer";
    await page.goto(`${url}/Viewer`);
    await page.locator("#sessionIDInput").fill("123456789");
    await page.locator("#nameInput").fill("me");
    await page.locator("#connectButton").click();
    // This comes from the server, so it means that the connection works.
    await page.getByText("Session ID not found.").first().waitFor();
    check(await page.evaluate(() => document.fonts.load("900 16px 'Font Awesome 7 Free'").then(x => x.length > 0)), "The icons didn't load.");

    check(errors.length === 0, `The browser reported errors:\n${errors.join("\n")}`);

    step = "Block an injected script";
    const injected = await page.evaluate(() => {
        const script = document.createElement("script");
        script.textContent = "window.injected = true";
        document.body.append(script);
        return window.injected === true;
    });
    check(!injected, "An injected script was able to run.");
    console.log("All browser checks passed.");
} catch (error) {
    const details = [
        `${step}: ${error.message}`,
        `Address: ${page?.url()}`,
        ...errors,
        `Page: ${(await page?.locator("body").innerText().catch(() => ""))?.slice(0, 800)}`,
        `Server: ${output.slice(-1200)}`
    ].join("\n");
    console.log(`::error title=Browser test::${details.replaceAll("%", "%25").replaceAll("\r", "").replaceAll("\n", "%0A")}`);
    process.exitCode = 1;
} finally {
    await browser?.close();
    server.kill();
}
