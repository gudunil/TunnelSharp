function setCulture(culture, returnUrl) {
    window.location.href = '/api/set-culture?culture=' + encodeURIComponent(culture) + '&returnUrl=' + encodeURIComponent(returnUrl);
}

function setCultureCookieAndReload(cookieValue) {
    document.cookie = '.AspNetCore.Culture=' + cookieValue + '; path=/; max-age=31536000; SameSite=Lax';
    window.location.reload();
}

// 语言切换按钮事件委托，避免内联 onclick 中的注入风险
document.addEventListener('click', function (e) {
    var btn = e.target.closest('[data-culture]');
    if (!btn) return;
    var culture = btn.getAttribute('data-culture');
    var returnUrl = btn.getAttribute('data-return-url') || '/';
    setCulture(culture, returnUrl);
});
