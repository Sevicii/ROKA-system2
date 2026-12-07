(() => {
 const dialog = document.getElementById('access-dialog');
 document.querySelectorAll('[data-access], [data-info]').forEach(button => button.addEventListener('click', () => {
 document.getElementById('info-title').textContent = button.dataset.info || 'Request Access';
 document.getElementById('info-copy').textContent = button.dataset.info ? 'Please contact your HR administrator for the applicable ' + button.dataset.info.toLowerCase() + '. Organization-approved policy documents have not been configured in ROKA yet.' : 'Please contact your HR administrator to request an employee account or support. Include your name and department. Account registration is handled by HR.';
 dialog.showModal();
 }));
})();
