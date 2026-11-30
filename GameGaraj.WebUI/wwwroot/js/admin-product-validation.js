(function () {
    document.querySelectorAll('[data-product-validation-form]').forEach(function (form) {
        var summary = document.getElementById(form.dataset.validationSummary);

        function getLabel(field) {
            if (field.dataset.fieldLabel) return field.dataset.fieldLabel;
            var label = form.querySelector('label[for="' + CSS.escape(field.id || '') + '"]');
            return label ? label.textContent.trim().replace(/\s+/g, ' ') : (field.name || 'Alan');
        }

        function clearFieldError(field) {
            if (!field.validity || !field.validity.valid) return;
            field.classList.remove('is-invalid');
            field.removeAttribute('aria-invalid');
            var wrapper = field.closest('.mb-3, .form-check, .row');
            var feedback = wrapper && wrapper.querySelector('.client-field-error');
            if (feedback) feedback.textContent = '';
            if (summary && form.querySelectorAll('.is-invalid').length === 0) {
                summary.classList.add('d-none');
                summary.replaceChildren();
            }
        }

        form.addEventListener('input', function (event) { clearFieldError(event.target); });
        form.addEventListener('change', function (event) { clearFieldError(event.target); });

        form.addEventListener('submit', function (event) {
            var invalidFields = Array.from(form.querySelectorAll('input, select, textarea'))
                .filter(function (field) { return field.willValidate && !field.validity.valid; });

            if (invalidFields.length === 0) return;
            event.preventDefault();

            invalidFields.forEach(function (field) {
                field.classList.add('is-invalid');
                field.setAttribute('aria-invalid', 'true');
                var wrapper = field.closest('.mb-3, .form-check, .row');
                var feedback = wrapper && wrapper.querySelector('.client-field-error');
                if (feedback) {
                    feedback.textContent = field.dataset.validationMessage ||
                        (field.validity.valueMissing ? 'Bu alan zorunludur.' : field.validationMessage);
                }
            });

            if (summary) {
                summary.replaceChildren();
                var title = document.createElement('strong');
                title.textContent = 'Ürünü kaydetmeden önce şu alanları düzeltin:';
                summary.appendChild(title);
                var list = document.createElement('ul');
                list.className = 'mb-0 mt-2';
                invalidFields.forEach(function (field) {
                    var item = document.createElement('li');
                    item.textContent = getLabel(field) + ': ' +
                        (field.dataset.validationMessage ||
                            (field.validity.valueMissing ? 'Bu alan zorunludur.' : field.validationMessage));
                    list.appendChild(item);
                });
                summary.appendChild(list);
                summary.classList.remove('d-none');
            }

            invalidFields[0].focus();
            invalidFields[0].scrollIntoView({ behavior: 'smooth', block: 'center' });
        });
    });
})();
